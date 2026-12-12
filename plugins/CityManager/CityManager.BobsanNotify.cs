using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using AOSharp.Clientless;
using AOSharp.Clientless.Logging;
using CityDwellers.Shared;
using Newtonsoft.Json.Linq;

namespace CityManager
{
    public partial class CityManager
    {
        private const string NotifyBotName = "Bobsan";
        private const string NotifyAdminName = "Apcmanager";
        private static bool IsNotifyAdmin =>
            string.Equals(Client.CharacterName, NotifyAdminName, StringComparison.OrdinalIgnoreCase);
        private const long NotifySpacingMs = 10000;
        private const long NotifyCharacterCooldownMs = 3600000;
        private static readonly Regex NotifyPresenceRegex = new Regex(
            @"^\s*({name})\s+has\s+logged\s+(?:on|off)\s*\.?\s*$"
                .Replace("{name}", CharacterNames.RegexToken),
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private readonly object _notifySync = new object();
        private readonly Queue<NotifyOptOut> _notifyQueue = new Queue<NotifyOptOut>();
        private readonly HashSet<string> _notifyPending =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _notifyLastAttempt =
            new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Stopwatch _notifyClock = Stopwatch.StartNew();
        private bool _notifyOptOutEnabled;
        private long _notifyNextAttemptMs;

        private sealed class NotifyOptOut
        {
            public string Character;
            public uint Recipient;
        }

        private void InitializeBobsanNotify()
        {
            // Deliberately opt-in: preparing this feature does not authorize
            // sending commands to another organization's bot.
            var root = JObject.Parse(File.ReadAllText(Path.Combine(_settingsDir, "citydwellers.json")));
            var manager = root.GetValue("Manager", StringComparison.OrdinalIgnoreCase) as JObject;
            var enabled = manager?.GetValue("BobsanNotifyOffEnabled", StringComparison.OrdinalIgnoreCase);
            _notifyOptOutEnabled = enabled != null && enabled.Type == JTokenType.Boolean &&
                enabled.Value<bool>();
            if (_notifyOptOutEnabled && !IsNotifyAdmin)
            {
                _notifyOptOutEnabled = false;
                Logger.Warning("Bobsan notification opt-out disabled for " + Client.CharacterName +
                    ": only " + NotifyAdminName + " can send notify off.");
                return;
            }
            Logger.Information("Bobsan notification opt-out: " +
                (_notifyOptOutEnabled ? "enabled" : "disabled") +
                ". Setting: Manager.BobsanNotifyOffEnabled.");
        }

        private void ObserveBobsanNotify(uint senderId, string senderName, string message)
        {
            if (!_notifyOptOutEnabled || senderId == 0 ||
                !string.Equals(senderName, NotifyBotName, StringComparison.OrdinalIgnoreCase))
                return;

            // Preserve row formatting for the existing online parser. Only rows
            // actually present are evidence; never expand a main to all its alts.
            if (OnlineHeadingRegex.IsMatch(message ?? string.Empty))
            {
                foreach (Match row in OnlineCharacterRegex.Matches(message ?? string.Empty))
                    QueueBobsanNotify(row.Groups[1].Value, senderId);
                return;
            }

            string plain = Regex.Replace(message ?? string.Empty, "<[^>]*>", string.Empty);
            Match presence = NotifyPresenceRegex.Match(plain);
            if (presence.Success)
                QueueBobsanNotify(presence.Groups[1].Value, senderId);
        }

        private void QueueBobsanNotify(string character, uint recipient)
        {
            if (!IsBuffServiceCharacter(character, _buffServiceCharacters)) return;
            lock (_notifySync)
            {
                long last;
                if (!_notifyOptOutEnabled || _publicWorkStopped ||
                    _notifyPending.Contains(character) ||
                    (_notifyLastAttempt.TryGetValue(character, out last) &&
                     _notifyClock.ElapsedMilliseconds - last < NotifyCharacterCooldownMs))
                    return;
                _notifyPending.Add(character);
                _notifyQueue.Enqueue(new NotifyOptOut { Character = character, Recipient = recipient });
            }
        }

        private void TickBobsanNotify()
        {
            if (!_notifyOptOutEnabled || _publicWorkStopped || !Client.InPlay || Client.Chat == null)
                return;
            // Share only the pacing clock. Bobsan grants admin to Apcmanager
            // alone; never delegate a command to the general sender pool.
            DateTime now = DateTime.UtcNow;
            if (_tellQueueLastSentUtc.HasValue &&
                now - _tellQueueLastSentUtc.Value <
                    TimeSpan.FromMilliseconds(TellQueue.SenderIntervalMilliseconds))
                return;

            lock (_notifySync)
            {
                long elapsed = _notifyClock.ElapsedMilliseconds;
                if (!_notifyOptOutEnabled || _publicWorkStopped ||
                    _notifyQueue.Count == 0 || elapsed < _notifyNextAttemptMs || !IsNotifyAdmin)
                    return;
                NotifyOptOut next = _notifyQueue.Dequeue();
                _notifyPending.Remove(next.Character);
                // Reserve limits before attempting. A send error or delayed reply
                // must never cause immediate retries. Fresh evidence after one
                // hour can queue another attempt; replies alone never queue work.
                _notifyLastAttempt[next.Character] = elapsed;
                _notifyNextAttemptMs = elapsed + NotifySpacingMs;
                _tellQueueLastSentUtc = now;
                try
                {
                    Client.SendPrivateMessage(next.Recipient, "notify off " + next.Character);
                    Logger.Information(NotifyAdminName + " sent Bobsan notify off " + next.Character + ".");
                }
                catch (Exception ex)
                {
                    Logger.Warning("Bobsan notification opt-out attempt failed for " +
                        next.Character + ": " + ex.Message);
                }
            }
        }
    }
}
