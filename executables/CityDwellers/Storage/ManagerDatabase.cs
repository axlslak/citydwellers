using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using CityBankers.Shared;
using CityBankers;
using Newtonsoft.Json;
using CityDwellers.Shared;
using MySqlConnector;
using Newtonsoft.Json.Linq;

namespace CityDwellers.Host
{
    // This instance lives only in the host's Manager service. Neither this source
    // nor the connector is included in client plugins.
    internal sealed partial class ManagerDatabase : IAccountingPersistence, IDisposable
    {
        internal const int CurrentSchemaVersion = 21;
        private readonly MySqlConnection _connection;
        private readonly BusinessTables _tables = new BusinessTables();
        private readonly Action<Exception> _failed;
        private bool _disposed;
        private readonly string _root;

        internal ManagerDatabase(string runtimeRoot, Action<Exception> failed)
        {
            if (!AppDomain.CurrentDomain.IsDefaultAppDomain())
                throw new InvalidOperationException("Only the Manager host owns SQL.");
            _root = runtimeRoot;
            _failed = failed ?? throw new ArgumentNullException(nameof(failed));
            var settings = JObject.Parse(File.ReadAllText(Path.Combine(runtimeRoot, "citydwellers.json")));
            var sql = settings.GetValue("MySql", StringComparison.OrdinalIgnoreCase) as JObject;
            if (sql == null) throw new InvalidOperationException("MySql settings are missing.");
            MySqlSslMode ssl;
            if (!Enum.TryParse((string)sql.GetValue("SslMode", StringComparison.OrdinalIgnoreCase) ?? "Required", true, out ssl) ||
                !Enum.IsDefined(typeof(MySqlSslMode), ssl)) throw new InvalidOperationException("Invalid MySql.SslMode.");
            var password = sql.GetValue("Password", StringComparison.OrdinalIgnoreCase);
            if (password == null || password.Type == JTokenType.Null) throw new InvalidOperationException("MySql.Password is required.");
            var builder = new MySqlConnectionStringBuilder
            {
                Server = Required(sql, "Host"), UserID = Required(sql, "User"), Database = Required(sql, "Database"),
                Password = (string)password, Port = (uint?)sql.GetValue("Port", StringComparison.OrdinalIgnoreCase) ?? 3306,
                SslMode = ssl, Pooling = false, ConnectionTimeout = 15, DefaultCommandTimeout = 60,
                AllowUserVariables = false, AllowLoadLocalInfile = false, DateTimeKind = MySqlDateTimeKind.Utc
            };
            if (builder.Port == 0 || builder.Port > 65535) throw new InvalidOperationException("Invalid MySql.Port.");
            _connection = new MySqlConnection(builder.ConnectionString);
            try { _connection.Open(); }
            catch { _connection.Dispose(); throw; }
        }
        private static string Required(JObject settings, string name)
        {
            string value = (string)settings.GetValue(name, StringComparison.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidOperationException("MySql." + name + " is required.");
            return value;
        }
        internal void Initialize()
        {
            using (var command = new MySqlCommand("CREATE TABLE IF NOT EXISTS cd_storage_version (version INT NOT NULL PRIMARY KEY) ENGINE=InnoDB", _connection)) command.ExecuteNonQuery();
            int version;
            using (var command = new MySqlCommand("SELECT COALESCE(MAX(version),0) FROM cd_storage_version", _connection)) version = Convert.ToInt32(command.ExecuteScalar());
            AccountingState state;
            if (version == 0)
            {
                using (var command = new MySqlCommand(
                    "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE() AND table_name <> 'cd_storage_version'", _connection))
                    if (Convert.ToInt32(command.ExecuteScalar()) != 0)
                        throw new InvalidOperationException("Database has tables but no current schema version. Legacy import is no longer supported. Use an empty database or restore a current-schema backup.");
                RuntimeLog.Write("Initializing empty business database (schema " + CurrentSchemaVersion + ").");
                _tables.Create(_connection);
                CreateSeenTables();
                CreatePlayerProfileTable();
                CreateBuffHistoryTable();
                CreateLandControlTable();
                UpgradeLandControl();
                state = new AccountingState
                {
                    Ledger = new ActiveLedgerState(), Stock = new CurrentStockState(),
                    Dispatch = new DispatchQueueState(), Withdrawals = new WithdrawalQueueState(),
                    LostItems = new LostItemsState()
                };
                _tables.Commit(_connection, new AccountingState { Reserve = null, Alts = null }, state, transaction =>
                {
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(@version)", _connection, transaction))
                    {
                        command.Parameters.AddWithValue("@version", CurrentSchemaVersion);
                        command.ExecuteNonQuery();
                    }
                });
            }
            else
            {
                if (version == 5)
                {
                    RuntimeLog.Write("Upgrading business schema 5 to 6: adding learned buff tables.");
                    // MySQL DDL commits independently. IF NOT EXISTS makes interruption
                    // between the two creates safe to resume before advancing the version.
                    _tables.Create(_connection, "cd_learned_buffs", "cd_learned_buff_nanos");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(6)", _connection)) command.ExecuteNonQuery();
                    version = 6;
                }
                if (version == 6)
                {
                    RuntimeLog.Write("Upgrading business schema 6 to 7: adding personal buff exclusions.");
                    _tables.Create(_connection, "cd_learned_buff_exclusions");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(7)", _connection)) command.ExecuteNonQuery();
                    version = 7;
                }
                if (version == 7)
                {
                    RuntimeLog.Write("Upgrading business schema 7 to 8: adding saved buffer catalogues.");
                    _tables.Create(_connection, "cd_buffer_catalogues", "cd_buffer_known_nanos",
                        "cd_buffer_offered_buffs", "cd_buffer_offered_nanos");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(8)", _connection)) command.ExecuteNonQuery();
                    version = 8;
                }
                if (version == 8)
                {
                    RuntimeLog.Write("Upgrading business schema 8 to 9: adding world boss observations.");
                    _tables.Create(_connection, "cd_worldboss_timers");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(9)", _connection)) command.ExecuteNonQuery();
                    version = 9;
                }
                if (version == 9)
                {
                    RuntimeLog.Write("Upgrading business schema 9 to 10: adding tracked player seen records.");
                    CreateSeenTables();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(10)", _connection)) command.ExecuteNonQuery();
                    version = 10;
                }
                if (version == 10)
                {
                    RuntimeLog.Write("Upgrading business schema 10 to 11: retaining player display details.");
                    CreatePlayerProfileTable();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(11)", _connection)) command.ExecuteNonQuery();
                    version = 11;
                }
                if (version == 11)
                {
                    RuntimeLog.Write("Upgrading business schema 11 to 12: retaining audited buff aliases, effects and nano metadata.");
                    _tables.Create(_connection, "cd_buffer_aliases", "cd_buffer_effects", "cd_buffer_nano_metadata");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(12)", _connection)) command.ExecuteNonQuery();
                    version = 12;
                }
                if (version == 12)
                {
                    RuntimeLog.Write("Upgrading business schema 12 to 13: retaining interrupted bag repairs.");
                    _tables.CreateBagRecoveryTables(_connection);
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(13)", _connection)) command.ExecuteNonQuery();
                    version = 13;
                }
                if (version == 13)
                {
                    RuntimeLog.Write("Upgrading business schema 13 to 14: retaining bag return destinations and paired surplus receipts.");
                    // MySQL and MariaDB both support information_schema. Check
                    // each column so interrupted DDL can resume safely.
                    foreach (var column in new[] {
                        new[] { "cd_pending_extractions", "final_bag_source", "LONGTEXT" },
                        new[] { "cd_pending_returns", "sender_receipt_verified", "TINYINT" },
                        new[] { "cd_pending_returns", "receiver_receipt_verified", "TINYINT" } })
                    {
                        using (var check = new MySqlCommand("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name=@table AND column_name=@column", _connection))
                        {
                            check.Parameters.AddWithValue("@table", column[0]); check.Parameters.AddWithValue("@column", column[1]);
                            if (Convert.ToInt32(check.ExecuteScalar()) == 0)
                                using (var alter = new MySqlCommand("ALTER TABLE `" + column[0] + "` ADD COLUMN `" + column[1] + "` " + column[2] + " NULL", _connection)) alter.ExecuteNonQuery();
                        }
                    }
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(14)", _connection)) command.ExecuteNonQuery();
                    version = 14;
                }
                if (version == 14)
                {
                    RuntimeLog.Write("Upgrading business schema 14 to 15: retaining direct bag-transfer destinations.");
                    using (var check = new MySqlCommand("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name='cd_pending_returns' AND column_name='destination'", _connection))
                        if (Convert.ToInt32(check.ExecuteScalar()) == 0)
                            using (var alter = new MySqlCommand("ALTER TABLE cd_pending_returns ADD COLUMN destination LONGTEXT NULL", _connection)) alter.ExecuteNonQuery();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(15)", _connection)) command.ExecuteNonQuery();
                    version = 15;
                }
                if (version == 15)
                {
                    RuntimeLog.Write("Upgrading business schema 15 to 16: retaining local inventory-bag emptying.");
                    using (var check = new MySqlCommand("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name='cd_pending_extractions' AND column_name='local_storage'", _connection))
                        if (Convert.ToInt32(check.ExecuteScalar()) == 0)
                            using (var alter = new MySqlCommand("ALTER TABLE cd_pending_extractions ADD COLUMN local_storage TINYINT NULL", _connection)) alter.ExecuteNonQuery();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(16)", _connection)) command.ExecuteNonQuery();
                    version = 16;
                }
                if (version == 16)
                {
                    RuntimeLog.Write("Upgrading business schema 16 to 17: retaining batched surplus bag manifests.");
                    _tables.Create(_connection, "cd_return_bags", "cd_return_bag_items");
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(17)", _connection)) command.ExecuteNonQuery();
                    version = 17;
                }
                if (version == 17)
                {
                    RuntimeLog.Write("Upgrading business schema 17 to 18: retaining banker credit-transfer evidence.");
                    foreach (var column in new[] {
                        new[] { "peer_character", "LONGTEXT" }, new[] { "credit_amount", "INT" },
                        new[] { "credit_before", "INT" }, new[] { "credit_after", "INT" } })
                    {
                        using (var check = new MySqlCommand("SELECT COUNT(*) FROM information_schema.columns WHERE table_schema=DATABASE() AND table_name='cd_pending_custody' AND column_name=@column", _connection))
                        {
                            check.Parameters.AddWithValue("@column", column[0]);
                            if (Convert.ToInt32(check.ExecuteScalar()) == 0)
                                using (var alter = new MySqlCommand("ALTER TABLE cd_pending_custody ADD COLUMN `" + column[0] + "` " + column[1] + " NULL", _connection)) alter.ExecuteNonQuery();
                        }
                    }
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(18)", _connection)) command.ExecuteNonQuery();
                    version = 18;
                }
                if (version == 18)
                {
                    RuntimeLog.Write("Upgrading business schema 18 to 19: retaining completed buff history.");
                    CreateBuffHistoryTable();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(19)", _connection)) command.ExecuteNonQuery();
                    version = 19;
                }
                if (version == 19)
                {
                    RuntimeLog.Write("Upgrading business schema 19 to 20: retaining observed land control announcements.");
                    CreateLandControlTable();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(20)", _connection)) command.ExecuteNonQuery();
                    version = 20;
                }
                if (version == 20)
                {
                    RuntimeLog.Write("Upgrading business schema 20 to 21: local tower scouting and stable event sequences.");
                    UpgradeLandControl();
                    using (var command = new MySqlCommand("INSERT INTO cd_storage_version(version) VALUES(21)", _connection)) command.ExecuteNonQuery();
                    version = 21;
                }
                if (version != CurrentSchemaVersion) throw new InvalidOperationException("Unsupported business schema version " + version + ". Legacy migration is no longer supported; current schema is " + CurrentSchemaVersion + ".");
                RuntimeLog.Write("Loading relational business rows into Manager RAM.");
                state = _tables.Load(_connection);
            }
            RuntimeLog.Write("Business rows loaded; loading settings.");
            state.BankTerminal = Configuration<BankTerminalState>("citybankers-bank-terminal.json") ?? new BankTerminalState();
            state.PhatzPolicy = Configuration<PhatzPolicyState>("citybankers-phatz-policy.json") ?? new PhatzPolicyState();
            state.PhatzPolicy.Items = state.PhatzPolicy.Items ?? new List<PhatzPolicyItem>();
            state.PhatzPolicy.DisabledAoIds = state.PhatzPolicy.DisabledAoIds ?? new List<int>();
            state.PhatzPolicy.KnownPairs = state.PhatzPolicy.KnownPairs ?? new List<ItemTemplatePair>();
            state.ItemPairs = Configuration<List<ItemTemplatePair>>("items-pairs.json") ?? new List<ItemTemplatePair>();
            if (state.ItemIndex == null)
            {
                var items = (state.Ledger?.Items ?? new List<ActiveLedgerItem>())
                    .Concat(state.ItemHistory.SelectMany(row => new[] { row.Item, row.CurrentItem })).Where(item => item != null);
                state.ItemIndex = new SymbiantIndexState { Items = items.GroupBy(item => item.AoId).Select(group =>
                {
                    var item = group.FirstOrDefault(row => !string.IsNullOrWhiteSpace(row.Name)) ?? group.First();
                    return new SymbiantIndexItem { AoId = item.AoId, HighId = item.HighId, Ql = item.Ql, Family = item.Family, Name = item.Name };
                }).ToList() };
            }
            state.Alts = state.Alts ?? new AltState();
            state.Alts.Groups = state.Alts.Groups ?? new List<AltGroupState>();
            ManagerMemory.InitializeAccounting(state, this);
            ManagerMemory.InitializePlayerSeen(LoadSeen(), this);
            ManagerMemory.InitializePlayerProfiles(LoadPlayerProfiles(), this);
            ManagerMemory.InitializeBuffHistory(LoadBuffHistory(), this);
            ManagerMemory.InitializeLandControl(LoadLandControl(), LoadLandControlReports(), this);
        }

        private T Configuration<T>(string name) where T : class
        {
            string path = Path.Combine(_root, "config", name);
            return File.Exists(path) ? JsonConvert.DeserializeObject<T>(File.ReadAllText(path)) : null;
        }
        public void Commit(AccountingState previous, AccountingState next)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ManagerDatabase));
            // Manager serializes business commits. No heartbeat, SQL reader loop,
            // advisory lock, second connection or automatic transaction replay.
            // Reject an invalid proposed state before entering the persistence
            // failure boundary. The caller can hold its affected operation; no
            // SQL command or physical action has been authorized by this commit.
            var plan = _tables.Prepare(previous, next);
            try
            {
                _tables.Commit(_connection, plan);
                if (!ReferenceEquals(previous.BankTerminal, next.BankTerminal))
                    DiskFiles.WriteAllText(Path.Combine(_root, "config", "citybankers-bank-terminal.json"), JsonConvert.SerializeObject(next.BankTerminal, Formatting.Indented));
                if (!ReferenceEquals(previous.PhatzPolicy, next.PhatzPolicy))
                    DiskFiles.WriteAllText(Path.Combine(_root, "config", "citybankers-phatz-policy.json"), JsonConvert.SerializeObject(next.PhatzPolicy, Formatting.Indented));
                if (!ReferenceEquals(previous.ItemPairs, next.ItemPairs))
                    DiskFiles.WriteAllText(Path.Combine(_root, "config", "items-pairs.json"), JsonConvert.SerializeObject(next.ItemPairs, Formatting.Indented));
            }
            catch (Exception error)
            {
                _failed(error);
                throw;
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _connection.Dispose();
        }
    }
}
