using System;
using MySqlConnector;

namespace CityDwellers.Host
{
    internal sealed partial class ManagerDatabase
    {
        internal void CheckForHandover(Action<string> pass, Action<string> warn, Action<string> fail)
        {
            // SELECT only: an absent/old database must never be initialized or
            // upgraded by an inspection of a successor's installation.
            using (var command = new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables " +
                "WHERE table_schema=DATABASE() AND table_name='cd_storage_version'", _connection))
                if (Convert.ToInt32(command.ExecuteScalar()) != 1)
                {
                    fail("SQL has no visible cd_storage_version table. Restore the existing database or check permissions. Normal startup can create empty state; that would not recover the existing bank.");
                    return;
                }

            int version;
            using (var command = new MySqlCommand("SELECT COALESCE(MAX(version),0) FROM cd_storage_version", _connection))
                version = Convert.ToInt32(command.ExecuteScalar());
            if (version >= 5 && version < CurrentSchemaVersion)
            {
                warn("SQL schema " + version + " is supported for startup upgrade to " + CurrentSchemaVersion + ". Keep a backup before starting; current-schema table checks were skipped. Run this check again after the upgrade.");
                return;
            }
            if (version != CurrentSchemaVersion)
            {
                fail("SQL schema " + version + " is not a recoverable current installation for this build (expected " + CurrentSchemaVersion + "). Restore a compatible backup; inspection made no changes.");
                return;
            }

            _tables.CheckReadAccess(_connection);
            foreach (string select in new[] {
                "SELECT name,character_id,tracked_utc,reported_utc,reported_online,online_utc,offline_utc,reporter FROM cd_seen LIMIT 0",
                "SELECT id,name,character_id,online,observed_utc,reporter FROM cd_seen_events LIMIT 0",
                "SELECT name,level,alien_level,profession,updated_utc FROM cd_player_profiles LIMIT 0",
                "SELECT id,completed_utc,recipient_id,recipient,caster,nano_id,nano_name,paid,buff_profession,caster_profession FROM cd_buff_history LIMIT 0",
                "SELECT " + LandControlColumns + ",event_sequence FROM cd_land_control_events LIMIT 0",
                "SELECT " + LandControlReportColumns + " FROM cd_land_control_reports LIMIT 0" })
                using (var command = new MySqlCommand(select, _connection))
                using (var reader = command.ExecuteReader()) { }
            pass("SQL schema " + CurrentSchemaVersion + ": working-state tables and required columns are readable. No upgrades or writes performed.");

            using (var command = new MySqlCommand("SELECT " +
                "(SELECT COUNT(*) FROM cd_ledger_entries),(SELECT COUNT(*) FROM cd_stock_entries)," +
                "(SELECT COUNT(*) FROM cd_storage_workers),(SELECT COUNT(*) FROM cd_transactions)," +
                "(SELECT COUNT(*) FROM cd_withdrawal_orders)", _connection))
            using (var reader = command.ExecuteReader())
            {
                reader.Read();
                pass("SQL row counts: ledger=" + reader.GetInt64(0) + "; stock=" + reader.GetInt64(1) +
                    "; storage workers=" + reader.GetInt64(2) + "; transactions=" + reader.GetInt64(3) +
                    "; withdrawals=" + reader.GetInt64(4) + ". Compare with the source installation.");
                if (reader.GetInt64(0) == 0 && reader.GetInt64(1) == 0 && reader.GetInt64(2) == 0)
                    warn("SQL contains no ledger entries, stock entries or storage workers. An empty schema is not evidence of a recovered bank. Confirm the intended database and backup.");
            }
        }
    }
}
