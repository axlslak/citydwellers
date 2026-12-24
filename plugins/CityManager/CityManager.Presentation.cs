using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AOSharp.Clientless.Logging;
using CityDwellers.Shared;
using Newtonsoft.Json;

namespace CityManager
{
    public partial class CityManager
    {
        // Owner-adjustable organization blob budget baseline in UTF-8 bytes.
        // Only the owner changes the runtime limit with #orgchat size.
        // Ordinary delivery feedback never changes it.
        private const int OrgBlobPageSize = 6400;
        private const int OrgBlobMinPageSize = 512;
        private const int OrgBlobMaxPageSize = 32768;
        private const int GuestBlobPageSize = 8000;
        private const int TellBlobPageSize = 7200;

        private const string ColorTitle = "#89D2E8";
        private const string ColorGood = "#00DE42";
        private const string ColorWarn = "#F79410";
        private const string ColorBad = "#FF5050";
        private const string ColorCommand = "#F5C542";
        private const string ColorMuted = "#A0A0A0";
        private const string ColorText = "#FFFFFF";

        private void ProcessHelpCommand(
            string[] parts,
            ReplyTarget target,
            bool isAdmin)
        {
            string topic = parts.Length <= 1
                ? "overview"
                : string.Join(" ", parts.Skip(1)).Trim().ToLowerInvariant();

            string body;
            string title;
            if (!TryBuildHelpTopic(topic, target, isAdmin, out title, out body))
            {
                string unknown =
                    "<font color='" + ColorBad + "'>No help topic named " +
                    EscapeBlobText(topic) + ".</font>\n\n" +
                    "Open " + CommandLink(target, "help", "Help overview") +
                    " or " + CommandLink(target, "help commands", "Command list") + ".";
                Reply(target, BuildBlobLinks(target, "Help", "Help: unknown topic", unknown));
                return;
            }

            List<string> links = BuildBlobLinks(target, title, "Help: " + title, body);
            Reply(
                target,
                links.Select(link => "<font color='" + ColorTitle + "'>City Dwellers Help</font> " + link));
        }

        private bool TryBuildHelpTopic(
            string topic,
            ReplyTarget target,
            bool isAdmin,
            out string title,
            out string body)
        {
            title = "Overview";
            body = null;

            switch (topic)
            {
                case "orgchat":
                case "test-orgchat":
                    title = "Organization chat controls";
                    body = HelpHeader(title, "Restricted to Kavem and his known alts; administrator access alone does not grant these controls.") +
                        HelpSyntaxLine(target, "orgchat", "Show the configured limit in UTF-8 transport bytes.") +
                        HelpSyntaxLine(target, "orgchat size <bytes>", "Save a limit from 512 to 32768 bytes; takes effect immediately and survives restarts.") +
                        HelpSyntaxLine(target, "test-orgchat", "Run a manual search using at most 14 test messages. Results are private; the configured limit stays unchanged.") +
                        HelpSyntaxLine(target, "test-orgchat <bytes>", "Send exactly one test at that size.") +
                        HelpSyntaxLine(target, "test-orgchat stop", "Stop the active test.") +
                        "\nNormal replies never probe, adjust the size or retry in org. Buff catalogues answer privately. " +
                        "Other org blobs offer one page, with further pages requested by tell.";
                    return true;

                case "":
                case "help":
                case "overview":
                    body = BuildHelpOverview(target, isAdmin);
                    return true;

                case "commands":
                case "cmd":
                case "cmdlist":
                case "list":
                    title = "Command List";
                    body = BuildCommandList(target, isAdmin);
                    return true;

                case "syntax":
                    title = "Command Syntax";
                    body = HelpHeader(
                        "How commands work",
                        "Use commands naturally in a tell, or prefix them with # in organization and guest chat.") +
                        HelpSyntaxLine(target, "help [topic]", "Open the manual or a specific topic.") +
                        HelpSyntaxLine(target, "status", "Open the live Manager status blob.") +
                        HelpSyntaxLine(target, "buffers", "Show buffer readiness and queue counts.") +
                        HelpSyntaxLine(target, "buff list", "Open the available buff catalogue; bufflist still works.") +
                        HelpSyntaxLine(target, "buff mine", "Edit your remembered buff selections.") +
                        HelpSyntaxLine(target, "buff add [buff tag...]", "Select and request buffs; cast remains an alias.") +
                        HelpSyntaxLine(target, "buff redo", "Refresh recognized active buffs; buff rebuff and rebuff also work.") +
                        HelpSyntaxLine(target, "buff macro", "Build a macro for recognized active buffs; buffmacro also works.") +
                        "\n<font color='" + ColorMuted + "'>Words in [brackets] are values you supply. " +
                        "A vertical bar means choose one option. Commands and buttons are case-insensitive.</font>";
                    return true;

                case "is":
                    title = "Player presence";
                    body = HelpHeader("Player presence", "Live buddy reports through Manager's configured chat proxy, including known alts.") +
                        HelpSyntaxLine(target, "is <character>", "Track the character and known alts, and report who is online. Missing reports remain unknown.") +
                        "Tracked names and actual online/offline observations are saved across restarts.";
                    return true;

                case "online":
                    title = "Online";
                    body = HelpHeader("Online", "Characters grouped by known main and alts, with profession icons, level and known alien level.") +
                        HelpSyntaxLine(target, "online", "Show player and character counts. Each character appears once, marked Org, Guest, or both.") +
                        "Org presence is reported by Bobsan. Guest observations may miss silent departures. Missing character details stay unknown and never hide a character.";
                    return true;

                case "wb":
                    title = "World bosses";
                    body = HelpHeader("World bosses", "Tarasque, Vizaresh and The Hollow Reaper, tracked from native AO announcements and saved across restarts.") +
                        HelpSyntaxLine(target, "wb [tara|vizaresh|reaper]", "Show observed immunity timers and expected respawn after an observed kill.") +
                        "No announcement observed yet means the timer is unknown. Other bots and timer websites are not required.";
                    return true;

                case "lc":
                case "attacks": case "battles": case "battle": case "victory": case "hot": case "scout": case "remscout":
                case "needsscout": case "towerstats": case "towertype": case "towerqty": case "sites": case "plant":
                    title = "Land control";
                    body = HelpHeader("Land control", "Local tower geography, scouting and battle history. Replies only in tells or guest chat. No external tower feed.") +
                        HelpSyntaxLine(target, "lc", "List tower playfields, with recent battles.") +
                        HelpSyntaxLine(target, "lc <playfield> [site]", "Site names, build QLs, waypoints and last locally observed state. Playfield names, short names and IDs work.") +
                        HelpSyntaxLine(target, "lc org [name|ID]", "Known organization sites, controller types and total observed CT QL. Defaults to our organization; ours is an alias.") +
                        HelpSyntaxLine(target, "lc all|open|hot|closed|penalty|unplanted|disabled|new [omni|clan|neutral|all] [player level] [time]", "Filter local sites. Player level means its PvP CT QL range. Time is a future offset for open/closed, or lookback for new (default 2h).") +
                        HelpSyntaxLine(target, "lc unknown|occupied", "Unknown state or observed occupancy. Missing information is never treated as empty.") +
                        HelpSyntaxLine(target, "lc ql <QL|low-high>", "Static sites whose build ranges overlap the requested QLs; lc QL also works when the number is not a playfield ID.") +
                        HelpSyntaxLine(target, "attacks [playfield] [site] [--defender_org=name] [--attacker_org=name] [--attacker=name|ID] [--victory=true|false|all] [--page=N]", "Ten battles per page, with attackers and correlated outcomes. Finished includes base-loss notices. Filters accept % or * wildcards and multiple words.") +
                        HelpSyntaxLine(target, "attacks battle <ID>", "Battle times, recorded duration, all attackers and their locally cached profiles. Attacker pages use --page=N.") +
                        HelpSyntaxLine(target, "attacks org <pattern> | attacks player <pattern>", "Search either organization or an attacking character. battles, battle and victory are Tyrbot-compatible attacks aliases; victory keeps the same default all-outcomes filter.") +
                        HelpSyntaxLine(target, "hot [faction] [player level] [time]", "Alias for lc open. No tower broadcasts.") +
                        HelpSyntaxLine(target, "scout <playfield> <site> <CT inspection text|empty>", "Org members record their own CT inspection (including Created at UTC), or an observed empty site.") +
                        HelpSyntaxLine(target, "scout add <playfield> <site> --ql=N --org=Name --faction=Clan [--planted=UTC]", "Local structured scouting; optional --org_id, --x/--y, --conductors, --turrets, --close=HH:mm:ss and --penalty=UTC.") +
                        HelpSyntaxLine(target, "scout rem|remove <playfield> <site>", "Remove current scouting state with a retained tombstone; originals/history are never deleted. remscout is an alias.") +
                        HelpSyntaxLine(target, "needsscout [playfield]", "Sites lacking usable current local state. sites aliases lc all; plant lists only explicitly reported empty sites, without claiming plantability.") +
                        HelpSyntaxLine(target, "towerstats [duration]", "Received attack/outcome/damage counts by faction, default 24h; repeats remain evidence.") +
                        HelpSyntaxLine(target, "towertype [QL] | towerqty [level]", "Controller type and personal tower allowance references.") +
                        HelpSyntaxLine(target, "lc last|victories|lost|damage|destroyed [page N]", "Original classified event history, separate from the battle view.") +
                        "Use --page=N on site lists. Durations: 30m, 2h, 1d6h. All original service occurrences are retained before parsing. " + LandControlEvidenceNote;
                    return true;

                case "changelog":
                    title = "Changelog";
                    body = HelpHeader("Changelog", "Show the latest 25 owner-written entries.") +
                        HelpSyntaxLine(target, "changelog", "Open the changelog.");
                    return true;

                case "items":
                case "i":
                case "itemid":
                    title = "Items";
                    body = HelpHeader("Items", "Search your local item database. Alias: i.") +
                        HelpSyntaxLine(target, "items [QL] <name words> [-excluded-word] [--page N]", "All name words must match; minus excludes a word. QL selects within observed low/high ranges, or exact QL for unpaired templates.") +
                        HelpSyntaxLine(target, "itemid <AOID>", "Open an exact template with NoDrop, Unique, Stackable and splitting attributes.") +
                        "\nExamples: #items combined commando; #items 300 combined; #itemid 257110.\n" +
                        "Ranges use actual low/high pairs from policy, ledger and observed trades. Unpaired templates remain exact; in-game availability is not inferred.";
                    return true;

                case "bankid":
                    title = "Bank Terminal";
                    body = CommandHelp(target, "bankid [Instance]",
                        "Show or update the office bank terminal's current Instance number.",
                        "Copy the decimal Instance shown in game. Saving retries closed banks immediately; no restart. Check status afterward. Reposting the same number retries it too.",
                        "Admins or Squad Commander and higher, including verified officer alts",
                        "Example: #bankid 1477725977. The value is saved across restarts.");
                    return true;

                case "status":
                    title = "Status";
                    body = CommandHelp(
                        target,
                        "status",
                        "Open one operational view of the Manager, cloak, workers, banker occupancy, storage work, withdrawals, recovery, tell queue, raid workflow, alt cache, and membership roster.",
                        "This is the first command to use when something feels stuck. Manager uptime is monotonic, so clock changes cannot make it lie.",
                        "Member",
                        null);
                    return true;

                case "buff":
                case "buffs":
                    title = "Buffs";
                    body = HelpHeader("Buffs", "Choose buffs and edit the profile Manager remembers for your character. Alias: buffs.") +
                        HelpSyntaxLine(target, "buff list", "Show every available buff. Alias: bufflist.") +
                        HelpSyntaxLine(target, "buff mine", "Show your remembered buffs with Remove buttons; delivered privately.") +
                        HelpSyntaxLine(target, "buff add <tag, name or ID>", "Select and request a buff. Aliases: buff cast, cast. Multiple tags still work.") +
                        HelpSyntaxLine(target, "buff remove <tag, name or ID>", "Forget a buff and stop learning/automatically refreshing it until you add it again. Aliases: del, rem. Does not cancel a nano already in NCU.") +
                        HelpSyntaxLine(target, "buff redo", "Refresh recognized buffs currently active in your NCU. Alias: buff rebuff; rebuff still works.") +
                        HelpSyntaxLine(target, "buff macro", "Create a macro from recognized active buffs. buffmacro still works; generated macros use buff add.") +
                        HelpSyntaxLine(target, "buff last [page]", "Show the latest ten distinct mains served, their all-time saved buff totals and served alts; Next page continues through older mains by tell.") +
                        HelpSyntaxLine(target, "buff top", "Rank all served mains by saved completed buffs, excluding our own bots. Click a main for alts and complete delivery details.") +
                        HelpSyntaxLine(target, "buff <person> [page]", "Show a main and their served alts, totals and complete saved deliveries. Results open one window at a time; Next page continues by tell.") +
                        "\nDelivery history is saved across full service restarts, beginning with this version. Self-buffs, failures and retries do not count. A team cast counts once for the requesting character. Known alts group under their main; service toons are excluded from top and last. Existing host-run service counters remain separate.";
                    return true;

                case "bufflist":
                    title = "Buffer Buff Catalogue";
                    body = CommandHelp(
                        target,
                        "bufflist",
                        "Open Apcmanager's cached catalogue of buffs advertised by the buffer fleet.",
                        "The catalogue is rendered only from ManagerMemory capability snapshots. Offline buffers remain visible as cached capability; READY means at least one current buffer is fresh and ready.",
                        "Public",
                        "Opening the list is read-only. Each buff tag is a command link back to Apcmanager cast.");
                    return true;

                case "cast":
                    title = "Cast Buffs";
                    body = CommandHelp(
                        target,
                        "cast [buff tag...]",
                        "Alias for buff add. Select and request buff tags, an exact buff name or nano ID through Apcmanager while preserving the existing buffer queue and profession routing.",
                        "A ready buffer that can actually see your character claims the request and lets Mali route each requested buff to the appropriate profession. Use bufflist to discover tags.",
                        "Athen Paladins member",
                        "Examples: #cast ag; #cast tsma pmmo. Direct tells to buffers are intentionally retired.");
                    return true;

                case "rebuff":
                    title = "Rebuff";
                    body = CommandHelp(
                        target,
                        "buff redo",
                        "Alias: buff rebuff or rebuff. Scan your visible current NCU buffs and re-request the ones recognized by Mali's buff catalogue.",
                        "A ready buffer that can see your character performs the same NCU scan the old direct-buffer command used.",
                        "Athen Paladins member",
                        "This re-requests recognized buffs currently active on you; buffer preparation is configured separately per character.");
                    return true;

                case "buffmacro":
                    title = "Buff Macro";
                    body = CommandHelp(
                        target,
                        "buff macro",
                        "Alias: buffmacro. Build a buffpreset macro from recognized buffs currently active in your NCU.",
                        "A ready buffer that can see your character performs the old Mali NCU scan; Apcmanager returns a macro using buff add.",
                        "Athen Paladins member",
                        "The generated macro uses /tell Apcmanager buff add ...; existing cast macros continue to work.");
                    return true;

                case "cloak":
                    title = "Cloak";
                    body = CommandHelp(
                        target,
                        "cloak [ap|goa]",
                        "Show both city cloaks, or select AP or GOA. Each result has its own state, shield timer, controller charge, observation age and history.",
                        "Examples: #cloak, #cloak ap, #cloak goa. A query only observes the controller. AP raid reservations are respected; an unavailable city does not hide the other result.",
                        "Organization or guest; administrators may also use tells",
                        null);
                    return true;

                case "raid":
                case "raidassist":
                case "cancel":
                    title = "Raids";
                    body = BuildRaidHelp(target);
                    return true;

                case "alts":
                    title = "Alts";
                    body = BuildAltHelp(target, isAdmin);
                    return true;

                case "cru":
                    title = "CRU Pickup";
                    body = CommandHelp(target, "cru", "Request one Upgraded Controller Recompiler Unit.",
                        "Wait for the ready tell, then trade with Kbcentral within three minutes. CRU shares your normal pickup order and can be collected with other ready items. Donate CRU by trading with Kbcentral; it stays stacked there.",
                        "Athen Paladins member", "CRU is not included in stock listings or donor totals.");
                    return true;

                case "get":
                case "withdraw":
                    title = "Bank Pickup";
                    body = CommandHelp(
                        target,
                        "get <AO item ID> [QL]",
                        "Add an available item to your order: up to three items per member and four orders across the bank.",
                        "Each addition and arrival refreshes your three-minute pickup clock. Wait for the ready tell, then trade with Kbcentral and confirm normally to collect ready items. Known alts share your order. Central may ask you to retry during an internal transfer. Donations can continue while orders await pickup.",
                        "Athen Paladins member",
                        "Alias: withdraw. An optional QL selects that exact quality. Reserved copies disappear from available stock. Confirm the player trade dialog normally; delivery is recorded only after AO Finished and inventory verification. Uncollected items return to storage.");
                    return true;

                case "lost":
                case "found":
                    title = topic == "lost" ? "Lost items" : "Found items";
                    body = CommandHelp(target, topic + " [item name]",
                        topic == "lost" ? "Browse unexpectedly missing items; intentional deletions and deliveries are excluded."
                            : "Browse current ledger items without a recorded donor.",
                        "Counts include all matches; windows show the newest 25. Search with words from the item name.",
                        "Athen Paladins member", "Read-only bookkeeping; these commands do not change stock.");
                    return true;

                case "pickups":
                case "taker":
                case "takers":
                    title = "Pickup Records";
                    body = CommandHelp(target, "takers [last|top|overview] [player <name ...>] [item <word ...>] [aoid <id ...>]",
                        "Show confirmed pickup totals and history.",
                        "Each verb owns arguments until the next verb or end. Player and AOID lists mean any listed value; every item word must match, in any order, ignoring case. No quotes needed. Combine filters with AND (optional &). Bare takers lists all saved confirmed deliveries; top ranks matching mains. Next page continues by tell.",
                        "Athen Paladins member", "Aliases: taker, takers, pickups. A named main includes their alts; a named alt selects that recorded requester only. Invalid/locally unknown names reject the query. Includes CRU; only confirmed deliveries count. Times UTC.");
                    return true;

                case "donor":
                case "donors":
                    title = "Donation Records";
                    body = CommandHelp(target, "donors [last|top|overview] [player <name ...>] [item <word ...>] [aoid <id ...>]",
                        "Browse donor totals and recorded donation history, including known alts.",
                        "Each verb owns arguments until the next verb or end. Example: donors player Kavey Phobius item intel brain sup aoid 123 456. Any listed player AND all item fragments AND either AOID must match. No quotes needed. Bare donors lists all saved donations. Org shows one page there; later pages arrive by tell.",
                        "Athen Paladins member", "A named main includes their alts; a named alt selects that donor only. Invalid/locally unknown player names reject the query. No silent spelling corrections.");
                    return true;

                case "bank":
                case "bankers":
                case "donation":
                    title = "City Bankers";
                    body = HelpHeader(title, "Stock, donations, pickup and current work.") +
                        HelpMenuLine(target, "lost", "Lost", "Unexpectedly missing items and their original records.") +
                        HelpMenuLine(target, "found", "Found", "Current items with no recorded donor.") +
                        HelpMenuLine(target, "stock", "Stock", "Browse available items; reserved copies are hidden.") +
                        HelpMenuLine(target, "phatz", "Phatz", "All available Phatz, counted and linked.") +
                        HelpMenuLine(target, "types", "Types", "AI and LE numbered biomaterials, including identified raw clumps.") +
                        HelpMenuLine(target, "help get", "Pickup help", "Up to three items per order; three-minute pickup window.") +
                        HelpMenuLine(target, "cru", "CRU", "Collect one CRU from Central.") +
                        HelpMenuLine(target, "donor", "Donors", "Donation totals and history.") +
                        HelpMenuLine(target, "pickups", "Pickups", "Pickup totals, latest, top, member and item history. Alias: takers.") +
                        HelpMenuLine(target, "status", "Live status", "Banker readiness, occupancy, storage work, withdrawals, recovery and tell queue.") +
                        "\nTrade with Kbcentral to donate up to 10 accepted items. Item notices identify what will be stored or deleted as excess. Accept when finished editing, then confirm the dialog normally.\n" +
                        "Removing an acceptance entry does not itself delete stored items. Lowering a positive limit leaves existing stock alone; future excess donations are deleted after verified receipt.\n";
                    return true;

                case "type":
                case "types":
                    title = "Kyr'Ozch Types";
                    body = CommandHelp(target, "type [number]",
                        "Browse AI and LE numbered biomaterials. Alias: types.",
                        "Types groups raw clumps and processed material by type number. Type 112, for example, lists its available QLs and forms with pickup links. GET reserves the displayed form and exact QL.",
                        "Athen Paladins member",
                        "Trade type clumps or processed numbered types with Kbcentral. Pristine, mutated, serum and unidentified clumps are not accepted.");
                    return true;

                case "stock":
                case "symb":
                case "symbs":
                case "spirit":
                case "spirits":
                case "dyna":
                case "nano":
                case "nanos":
                case "phat":
                case "phatz":
                    title = "Bank Stock";
                    body = CommandHelp(
                        target,
                        "stock",
                        "Show the complete CityBankers inventory overview.",
                        "Search with symb [family [slot [QL]]], spirit [slot [QL]], dyna [profession|name|QL], phatz [name|QL], or type [number]. Bare phatz lists every stocked type with copy counts, item icons and GET links. Long windows arrive as separate numbered messages.",
                        "Athen Paladins member",
                        isAdmin
                            ? "Administrators: phatz add [linked AO item] [-1|positive max], phatz remove [linked AO item or AOID], and phatz list manage accepted Phatz items."
                            : "Aliases: symbs; spirits; nano/nanos; phat.");
                    return true;

                case "guest":
                case "join":
                case "leave":
                    title = "Guest Channel";
                    body = BuildGuestHelp(target);
                    return true;

                case "shutdown":
                    title = "Shutdown City Dwellers";
                    body = CommandHelp(
                        target,
                        "shutdown",
                        "Stop all City Dwellers bots and the unified host.",
                        "One command takes effect without a confirmation prompt. The actor, authority, channel and UTC time are logged before stopping.",
                        "Squad Commander or higher (including verified officer alts), or administrator",
                        "This is terminal: a manual start is required. Use restart to recycle only Manager.");
                    return true;

                case "restart":
                    if (!isAdmin)
                        return false;
                    title = "Restart Manager";
                    body = CommandHelp(
                        target,
                        "restart",
                        "Restart Apcmanager and reconnect its AO session.",
                        "Use this when the clientless AO session has degraded, especially when organization output loses its LocalPlayer organization stat.",
                        "Administrator",
                        "Only Manager reconnects; the other City Dwellers bots remain online.");
                    return true;

                case "dump":
                case "diagnostics":
                    if (!isAdmin)
                        return false;
                    title = "Diagnostics";
                    body = CommandHelp(
                        target,
                        "dump",
                        "Write a timestamped diagnostic snapshot to disk and report its full path.",
                        "Use dump incidents to list recent transaction problems, then dump incident-ID for a small report. Problem reports are also saved automatically in MySQL. Bare dump saves Manager state and the latest 10,000 diagnostic lines; complete history stays in MySQL.",
                        "Administrator",
                        null);
                    return true;

                case "admin":
                case "admins":
                case "administration":
                    if (!isAdmin)
                        return false;
                    title = "Administration";
                    body = BuildAdminHelp(target);
                    return true;

                case "positions":
                case "buddies":
                case "home":
                case "wakeup":
                case "sleep":
                case "spinup":
                case "spindown":
                    if (!isAdmin)
                        return false;
                    title = "Buddies";
                    body = BuildBuddyHelp(target);
                    return true;

                case "member":
                case "member add":
                case "member del":
                case "member remove":
                case "memberlist":
                    if (!isAdmin)
                        return false;
                    title = "Membership";
                    body = BuildMembershipHelp(target);
                    return true;

                case "invite":
                case "kick":
                    if (!isAdmin)
                        return false;
                    title = "Guest Administration";
                    body = BuildGuestAdminHelp(target);
                    return true;

                case "ban":
                case "ban add":
                case "ban del":
                case "ban rem":
                case "ban remove":
                case "ban list":
                case "ban print":
                    if (!isAdmin)
                        return false;
                    title = "Access Control";
                    body = BuildAccessHelp(target);
                    return true;

                case "adminlist":
                case "admin add":
                case "admin del":
                    if (!isAdmin)
                        return false;
                    title = "Administrator List";
                    body = BuildAdministratorListHelp(target);
                    return true;

                case "recoverraid":
                    if (!isAdmin)
                        return false;
                    title = "Raid Recovery";
                    body = CommandHelp(
                        target,
                        "recoverraid [owner] [all|general] [level] [count]",
                        "Reconstruct a raid workflow after a Manager restart.",
                        "Use only when a real raid was in progress and its in-memory session was lost.",
                        "Administrator",
                        "Example: recoverraid Kavem all 200 6");
                    return true;
            }

            return false;
        }

        private string BuildHelpOverview(ReplyTarget target, bool isAdmin)
        {
            var body = new StringBuilder();
            body.Append(HelpHeader(
                "City Dwellers Manager",
                "A practical manual for city cloak, raids, alts, membership, and the bot workers that support them."));
            body.Append("<font color='").Append(ColorText)
                .Append("'>Choose a section. Every orange label is clickable.</font>\n\n");
            body.Append(HelpMenuLine(target, "help commands", "Command list", "Everything members can use."));
            body.Append(HelpMenuLine(target, "help status", "Status", "Health, uptime, workers, cloak, and active work."));
            body.Append(HelpMenuLine(target, "help bankid", "Bank terminal", "Update a changed bank terminal Instance in game."));
            body.Append(HelpMenuLine(target, "help bankers", "City Bankers", "Donations, stock, pickups, storage work and tell delivery."));
            body.Append(HelpMenuLine(target, "help cloak", "Cloak", "Cloak observation and raid timing."));
            body.Append(HelpMenuLine(target, "help wb", "World bosses", "Tarasque, Vizaresh and The Hollow Reaper timers."));
            body.Append(HelpMenuLine(target, "help lc", "Land control", "Observed tower attacks, victories and losses."));
            body.Append(HelpMenuLine(target, "help raid", "Raids", "Start, configure, assist, or cancel a raid."));
            body.Append(HelpMenuLine(target, "help alts", "Alts", "Main/alt lookup and cache behavior."));
            body.Append(HelpMenuLine(target, "help guest", "Guest channel", "Joining, leaving, and where replies go."));
            body.Append(HelpMenuLine(target, "help syntax", "Syntax", "Prefixes, arguments, and clickable commands."));

            if (isAdmin)
            {
                body.Append("\n<font color='").Append(ColorTitle).Append("'>Administrator manual</font>\n");
                body.Append(HelpMenuLine(target, "help admin", "Administration", "Members, bans, workers, guest access, and recovery."));
                body.Append(HelpMenuLine(target, "help buddies", "Buddies", "Worker lifecycle, positions, and home."));
                body.Append(HelpMenuLine(target, "help dump", "Diagnostics", "Create a log snapshot for debugging."));
            }

            body.Append("\n<font color='").Append(ColorMuted)
                .Append("'>In organization and guest chat, commands begin with #. In tells, # is optional.</font>");
            return body.ToString();
        }

        private void ProcessThanksCommand(string[] parts, ReplyTarget target)
        {
            if (parts.Length != 1)
            {
                Reply(target, Usage(target, "thanks"));
                return;
            }

            // Memorial spelling is literal. The displayed name and the
            // command sent by the link must both remain exactly Reapermann.
            const string ReapermannName = "Reapermann";

            string body =
                "<a href='chatcmd:///tell Bobsan !whois " + ReapermannName + "'>" +
                ReapermannName + "</a>\n" +
                "<a href='chatcmd:///tell Bobsan !whois Fuze'>Fuze</a>\n" +
                "<a href='chatcmd:///tell Bobsan !whois Snorre'>Snorre</a>\n" +
                "<a href='chatcmd:///tell Bobsan !whois Rampage007'>Rampage007</a>";

            Reply(
                target,
                BuildBlobLinks(
                    target,
                    "Those that have fallen",
                    "Those that have fallen",
                    body));
        }

        private string BuildCommandList(ReplyTarget target, bool isAdmin)
        {
            var body = new StringBuilder();
            body.Append(HelpHeader("Member commands", "The day-to-day City Dwellers command list."));
            body.Append(HelpSyntaxLine(target, "help [topic]", "Open help."));
            body.Append(HelpSyntaxLine(target, "status", "Open live system status."));
            body.Append(HelpSyntaxLine(target, "cloak [ap|goa]", "Check both city cloaks, or select AP or GOA."));
            body.Append(HelpSyntaxLine(target, "wb [tara|vizaresh|reaper]", "Show world boss announcements and timers."));
            body.Append(HelpSyntaxLine(target, "lc [last|attacks|victories|lost|damage|destroyed|ours|org <name>]", "Show tower announcements by tell or guest channel."));
            body.Append(HelpSyntaxLine(target, "buff list", "Open the cached buffer buff catalogue."));
            body.Append(HelpSyntaxLine(target, "buff mine", "Edit the buffs remembered for your character."));
            body.Append(HelpSyntaxLine(target, "buff add <tag, name or ID>", "Select and request buffs; cast remains an alias."));
            body.Append(HelpSyntaxLine(target, "buff remove <tag, name or ID>", "Stop automatic refresh for a selected buff."));
            body.Append(HelpSyntaxLine(target, "buff redo", "Refresh recognized active buffs; buff rebuff and rebuff also work."));
            body.Append(HelpSyntaxLine(target, "buff macro", "Build a buffpreset macro; buffmacro also works."));
            body.Append(HelpSyntaxLine(
                target,
                "stock",
                "Show all CityBankers stock families."));
            body.Append(HelpSyntaxLine(target,
                "symb [family [slot [targetQl]]]", "Search symbiants. Alias: symbs."));
            body.Append(HelpSyntaxLine(target,
                "spirit [slot [targetQl]]", "Search spirits like symbiants. Alias: spirits."));
            body.Append(HelpSyntaxLine(target,
                "dyna [profession|name|QL]", "Browse dyna nanos by profession (fixer, doc, enf, etc.), or search by nano name or QL. Aliases: nano, nanos."));
            body.Append(HelpSyntaxLine(target,
                "phatz [name|QL]", "List all Phatz with copy counts and GET links, or filter by name/QL. Alias: phat."));
            body.Append(HelpSyntaxLine(target,
                "type [number]", "Browse AI/LE biomaterials by type, QL and raw/processed form. Alias: types. Pickup links select the displayed QL."));
            body.Append(HelpSyntaxLine(
                target,
                "donors [last|top|overview] [player <name ...>] [item <word ...>] [aoid <id ...>]",
                "Browse all-time donor rankings and donation history."));
            body.Append(HelpSyntaxLine(
                target,
                "get <AO item ID> [QL]",
                "Reserve an item and collect it from Kbcentral within three minutes. Alias: withdraw."));
            body.Append(HelpSyntaxLine(target, "shutdown", "SC+/admins: stop ALL bots; manual start required."));
            body.Append(HelpSyntaxLine(target, "takers [last|top|overview] [player <name ...>] [item <word ...>] [aoid <id ...>]", "Confirmed pickup totals and history. Alias: takers."));
            body.Append(HelpSyntaxLine(target, "cru", "Collect one CRU from Kbcentral within three minutes."));
            body.Append(HelpSyntaxLine(target, "raid", "Open or resume raid setup."));
            body.Append(HelpSyntaxLine(target, "raid status", "View current raid information."));
            body.Append(HelpSyntaxLine(target, "cancel [raid-token]", "Cancel your active raid."));
            body.Append(HelpSyntaxLine(target, "online", "Show org/guest characters grouped by main, with level and profession."));
            body.Append(HelpSyntaxLine(target, "is <character>", "Check the character and known alts through proxy buddy tracking."));
            body.Append(HelpSyntaxLine(target, "changelog", "Show the latest 25 owner-written entries."));
            body.Append(HelpSyntaxLine(target, "thanks", "Remember those that have fallen."));
            body.Append(HelpSyntaxLine(target, "items [QL] <name words>", "Search item templates. Alias: i; itemid <AOID> shows attributes."));
            body.Append(HelpSyntaxLine(target, "alts [character]", "Show known mains and alts."));
            body.Append(HelpSyntaxLine(target, "join", "Ask for a guest-channel invite."));
            body.Append(HelpSyntaxLine(target, "leave", "Leave the guest channel."));

            if (IsOrgChatOwner(target.SenderName))
            {
                body.Append("\n<font color='").Append(ColorTitle).Append("'>Owner commands</font>\n");
                body.Append(HelpSyntaxLine(target, "orgchat", "Show or set the org chat limit; help orgchat explains the controls."));
                body.Append(HelpSyntaxLine(target, "test-orgchat", "Manually measure org delivery; never run by ordinary replies."));
            }

            if (isAdmin)
            {
                body.Append("\n<font color='").Append(ColorTitle).Append("'>Administrator commands</font>\n");
                body.Append(HelpSyntaxLine(target, "invite [character]", "Invite a character to guest chat."));
                body.Append(HelpSyntaxLine(target, "kick [character]", "Remove a character from guest chat."));
                body.Append(HelpSyntaxLine(target, "positions", "Open live Buddy positions."));
                body.Append(HelpSyntaxLine(target, "inventory [role|character]", "Inspect live banker inventory. Alias: inv."));
                body.Append(HelpSyntaxLine(target, "home [level|all|status]", "Start or inspect home movement."));
                body.Append(HelpSyntaxLine(target, "wakeup [level] [index]", "Start one Buddy."));
                body.Append(HelpSyntaxLine(target, "sleep [index]", "Stop one Buddy."));
                body.Append(HelpSyntaxLine(target, "wakeup [buffer]", "Restart one temporarily sleeping buffer."));
                body.Append(HelpSyntaxLine(target, "sleep [buffer]", "Temporarily unload one buffer for manual owner use."));
                body.Append(HelpSyntaxLine(target, "spinup [level] [count]", "Start a Buddy group."));
                body.Append(HelpSyntaxLine(target, "spindown [count]", "Stop a Buddy group."));
                body.Append(HelpSyntaxLine(target, "memberlist", "Show effective members."));
                body.Append(HelpSyntaxLine(target, "member [add|del] [character]", "Change live membership."));
                body.Append(HelpSyntaxLine(target, "adminlist", "Show administrators."));
                body.Append(HelpSyntaxLine(target, "admin [add|del] [character]", "Change administrators."));
                body.Append(HelpSyntaxLine(target, "ban add [character]", "Deny bot access."));
                body.Append(HelpSyntaxLine(target, "ban del [character]", "Remove a bot ban."));
                body.Append(HelpSyntaxLine(target, "ban list", "Show banned canonical identities."));
                body.Append(HelpSyntaxLine(target, "recoverraid [owner] [all|general] [level] [count]", "Recover a raid after restart."));
                body.Append(HelpSyntaxLine(target, "dump", "Save a diagnostic snapshot."));
                body.Append(HelpSyntaxLine(target, "trace [n|id]",
                    "List recent transfer timings, or print one transfer's timeline."));
                body.Append(HelpSyntaxLine(target, "restart", "Restart Apcmanager and its AO session."));
                body.Append(HelpSyntaxLine(target,
                    "phatz add [linked item] [-1|positive max]", "Accept the linked item family on Kbphatz; -1 keeps all. A finite limit counts known QL variants together. Excess incoming copies are deleted after receipt; existing stock is not trimmed."));
                body.Append(HelpSyntaxLine(target,
                    "phatz remove [linked AO item or AOID]", "Stop accepting that known Phatz family; this command does not delete stored items."));
                body.Append(HelpSyntaxLine(target,
                    "phatz list", "Open the accepted Phatz list with remove buttons."));
            }

            return body.ToString();
        }

        private string BuildRaidHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Raids",
                    "The Manager guides setup in a blob, coordinates Buddies and Flipper, and keeps the owner informed through each stage.") +
                HelpSyntaxLine(target, "raid", "Open or resume raid setup in organization or guest chat; linked alts share ownership.") +
                HelpSyntaxLine(target, "raid status", "View the current raid, requester and progress.") +
                HelpSyntaxLine(target, "cancel [raid-token]", "Cancel the raid you own; administrators may cancel any raid.") +
                HelpSyntaxLine(target, "raidassist [count] [raid-token]", "Officer button used to contribute additional raiders.") +
                HelpSyntaxLine(target, "raidassist level [level] [raid-token]", "Officer button used to choose an assistance level.") +
                "\n<font color='" + ColorMuted + "'>Raid setup is deliberately staged. Follow the buttons in the current blob; old buttons expire safely.</font>";
        }

        private string BuildAltHelp(ReplyTarget target, bool isAdmin)
        {
            var body = new StringBuilder();
            body.Append(HelpHeader(
                "Alts",
                "The Manager keeps a local main/alt cache and can refresh it from the configured external alt bot."));
            body.Append(HelpSyntaxLine(target, "alts", "Show your known alt family and refresh it."));
            body.Append(HelpSyntaxLine(target, "alts [character]", "Look up another character."));
            body.Append(HelpSyntaxLine(target, "alts list", "List cached alt groups."));

            if (isAdmin)
            {
                body.Append(HelpSyntaxLine(target, "alts add [main] [alt]", "Add or correct a cached relationship."));
                body.Append(HelpSyntaxLine(target, "alts del [character]", "Remove a cached relationship."));
                body.Append(HelpSyntaxLine(target, "alts recover", "Queue a full officer-alt recovery sweep."));
            }

            body.Append("\n<font color='").Append(ColorMuted)
                .Append("'>Authorization follows the canonical main, so an administrator's known alts inherit the same access.</font>");
            return body.ToString();
        }

        private string BuildGuestHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Guest channel",
                    "The guest channel is a shared place for commands and concise live Manager diagnostics.") +
                HelpSyntaxLine(target, "join", "Ask the Manager to invite you.") +
                HelpSyntaxLine(target, "leave", "Leave the Manager's private channel.") +
                "\n<font color='" + ColorMuted + "'>Connecting the channel never dumps earlier telemetry. New diagnostic events appear live; administrators save a MySQL snapshot with dump when history is needed.</font>";
        }

        private string BuildAdminHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Administration",
                    "Administrative commands change access, control worker characters, or recover state. Their individual pages explain intent and safe use.") +
                HelpMenuLine(target, "help member", "Membership", "Official roster plus live overrides.") +
                HelpMenuLine(target, "help adminlist", "Administrators", "Canonical admin identities.") +
                HelpMenuLine(target, "help ban", "Access control", "Explicit denies.") +
                HelpMenuLine(target, "help buddies", "Buddies", "Lifecycle and position tools.") +
                HelpMenuLine(target, "help invite", "Guest administration", "Invite and kick.") +
                HelpMenuLine(target, "help recoverraid", "Raid recovery", "Restart recovery only.") +
                HelpMenuLine(target, "help dump", "Diagnostics", "Save evidence for investigation.") +
                HelpMenuLine(target, "help restart", "Restart Manager", "Replace a degraded AO session.");
        }

        private string BuildBuddyHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Buddies",
                    "Buddies owns the raid characters. Commands target a level/index or a count and report completion back through the Manager.") +
                HelpSyntaxLine(target, "positions", "Open a colored position and health blob.") +
                HelpSyntaxLine(target, "wakeup [level] [index]", "Start one indexed character at a level.") +
                HelpSyntaxLine(target, "sleep [index]", "Stop one indexed character.") +
                HelpSyntaxLine(target, "spinup [level] [count]", "Start a counted group with a safety lease.") +
                HelpSyntaxLine(target, "spindown [count]", "Stop a counted group.") +
                HelpSyntaxLine(target, "home [level|all]", "Move active Buddies to their configured home positions.") +
                HelpSyntaxLine(target, "home status", "Show the retained home-job result.") +
                "\n<font color='" + ColorMuted + "'>Position detail is opened on demand. It is also recorded in diagnostics for an explicit dump, never sprayed into guest chat.</font>";
        }

        private string BuildMembershipHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Membership",
                    "Access starts with the official organization roster, then applies permanent and live overrides.") +
                HelpSyntaxLine(target, "memberlist", "Show the effective member list.") +
                HelpSyntaxLine(target, "member add [character]", "Add a live member override.") +
                HelpSyntaxLine(target, "member del [character]", "Remove a live member override.") +
                "\n<font color='" + ColorMuted + "'>remove, rem, and delete are accepted aliases for del.</font>";
        }

        private string BuildGuestAdminHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Guest administration",
                    "Invite or remove a named character from Apcmanager's private group.") +
                HelpSyntaxLine(target, "invite [character]", "Send a guest-channel invitation.") +
                HelpSyntaxLine(target, "kick [character]", "Remove a character from the guest channel.");
        }

        private string BuildAccessHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Access control",
                    "A ban is an explicit deny and overrides ordinary member access. Administrators cannot be banned. Known alts resolve to their canonical main.") +
                HelpSyntaxLine(target, "ban add [character]", "Add a canonical character identity to the ban list.") +
                HelpSyntaxLine(target, "ban del [character]", "Remove the canonical identity from the ban list.") +
                HelpSyntaxLine(target, "ban list", "Show every canonical identity currently banned.") +
                "\n<font color='" + ColorMuted + "'>rem and remove are accepted aliases for del; print is an alias for list.</font>";
        }

        private string BuildAdministratorListHelp(ReplyTarget target)
        {
            return HelpHeader(
                    "Administrator list",
                    "Administrators may use privileged commands. Known alts resolve to their canonical main.") +
                HelpSyntaxLine(target, "adminlist", "Show all administrators.") +
                HelpSyntaxLine(target, "admin add [character]", "Grant administrator access.") +
                HelpSyntaxLine(target, "admin del [character]", "Remove administrator access.") +
                "\n<font color='" + ColorMuted + "'>remove, rem, and delete are accepted aliases for del.</font>";
        }

        private string CommandHelp(
            ReplyTarget target,
            string syntax,
            string description,
            string spirit,
            string access,
            string example)
        {
            var body = new StringBuilder();
            body.Append(HelpHeader(syntax, description));
            body.Append("<font color='").Append(ColorTitle).Append("'>Access</font>\n")
                .Append(EscapeBlobText(access)).Append("\n\n")
                .Append("<font color='").Append(ColorTitle).Append("'>Why it exists</font>\n")
                .Append(EscapeBlobText(spirit)).Append("\n\n")
                .Append(HelpSyntaxLine(target, syntax, "Run this command."));

            if (!string.IsNullOrWhiteSpace(example))
                body.Append("\n<font color='").Append(ColorMuted).Append("'>")
                    .Append(EscapeBlobText(example)).Append("</font>");

            return body.ToString();
        }

        private string HelpHeader(string heading, string description)
        {
            return "<font color='" + ColorTitle + "'><b>" + EscapeBlobText(heading) +
                   "</b></font>\n" +
                   "<font color='" + ColorText + "'>" + EscapeBlobText(description) +
                   "</font>\n\n";
        }

        private string HelpMenuLine(
            ReplyTarget target,
            string command,
            string label,
            string description)
        {
            return "  " + CommandLink(target, command, label) +
                   "  <font color='" + ColorMuted + "'>" +
                   EscapeBlobText(description) + "</font>\n";
        }

        private string HelpSyntaxLine(
            ReplyTarget target,
            string syntax,
            string description)
        {
            string renderedSyntax = syntax.IndexOf('[') >= 0 ||
                string.Equals(syntax, "shutdown", StringComparison.OrdinalIgnoreCase)
                ? "<font color='" + ColorCommand + "'>" +
                  EscapeBlobText(syntax) + "</font>"
                : CommandLink(target, syntax, syntax);

            return "  " + renderedSyntax +
                   "\n    <font color='" + ColorMuted + "'>" +
                   EscapeBlobText(description) + "</font>\n";
        }

        private string CommandLink(
            ReplyTarget target,
            string command,
            string label)
        {
            string route;
            // Raid participation and cloak requests retain their public-channel
            // authorization. Browsing/detail links continue privately.
            if (target.IsOrg && (command == "raid" || command.StartsWith("raid ", StringComparison.OrdinalIgnoreCase) ||
                command.StartsWith("raidassist ", StringComparison.OrdinalIgnoreCase) ||
                command.StartsWith("cancel", StringComparison.OrdinalIgnoreCase) || command == "cloak" ||
                command.StartsWith("cloak ", StringComparison.OrdinalIgnoreCase)))
                route = "/o #" + command;
            else if (target.IsGuest)
                route = "/g Apcmanager #" + command;
            else
                route = "/tell Apcmanager #" + command;

            return "<a href='chatcmd://" + EscapeHref(route) + "'>" +
                   "<font color='" + ColorCommand + "'>" +
                   EscapeBlobText(label) + "</font></a>";
        }

        private void BeginServiceStatus(ReplyTarget target)
        {
            QueuePublicWork(target, () =>
            {
                bool raidFlipperBusy = IsRaidFlipperBusy();
                bool recoveryFlipperBusy = CityRaidAutomation.IsFlipperBusy();
                WorkerLinkStatus flipper = raidFlipperBusy
                    ? WorkerLinkStatus.Usable("reserved while watching City Controller charge")
                    : recoveryFlipperBusy
                        ? WorkerLinkStatus.Usable("reserved while checking cloak state")
                        : PingWorker(FlipperComponentName);
                WorkerLinkStatus buddies = PingWorker(BuddiesComponentName);

                string buddyActivity = buddies.IsUsable
                    ? GetBuddyActivitySummary()
                    : "Position inventory unavailable because Buddies is not linked.";
                string cloak = BuildCloakStatusSummary();
                string recovery = CityRaidAutomation.GetStatusText();
                string raid = BuildRaidStatusSummary(true);
                string alts = BuildAltStatusSummary();
                string membership = BuildMembershipStatusForBlob();
                string orgOutput = BuildOrgOutboundStatusSummary();
                BankerStatusSnapshot bankers = BuildBankerStatusSnapshot();

                string diagnostic =
                    "STATUS Manager=online uptime=" + FormatDuration(_managerUptime.Elapsed) +
                    "; " + alts +
                    "; Flipper=" + flipper.DiagnosticText +
                    "; Buddies=" + buddies.DiagnosticText +
                    "; Bankers=" + bankers.DiagnosticText +
                    "; " + buddyActivity;

                Logger.Information(diagnostic);
                RecordDiagnostic(diagnostic);

                string body = BuildStatusBody(
                    target,
                    flipper,
                    buddies,
                    buddyActivity,
                    cloak,
                    recovery,
                    raid,
                    alts,
                    membership,
                    orgOutput,
                    bankers);

                List<string> links = BuildBlobLinks(target, "City Dwellers Status", "Open status", body, BuildStatusHeading());
                string healthColor = flipper.IsUsable && buddies.IsUsable && bankers.IsUsable
                    ? ColorGood
                    : ColorWarn;

                Reply(
                    target,
                    links.Select(link => "<font color='" + healthColor + "'>Manager online</font> " +
                    "<font color='" + ColorMuted + "'>uptime " +
                    EscapeBlobText(FormatDuration(_managerUptime.Elapsed)) +
                    "</font> " + link));
            });
        }

        private string BuildStatusBody(
            ReplyTarget target,
            WorkerLinkStatus flipper,
            WorkerLinkStatus buddies,
            string buddyActivity,
            string cloak,
            string recovery,
            string raid,
            string alts,
            string membership,
            string orgOutput,
            BankerStatusSnapshot bankers)
        {
            var body = new StringBuilder();
            body.Append(StatusSection("Manager"));
            body.Append(StatusLine(true, "State", "Online and answering commands"));
            body.Append(StatusLine(true, "Uptime", FormatDuration(_managerUptime.Elapsed)));
            body.Append(StatusLine(true, "Started", _managerStartedUtc.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture)));
            body.Append(StatusLine(_charInPlay, "AO session", _charInPlay ? "Character is in play" : "Waiting for character-in-play"));
            body.Append(StatusLine(_devChannelConfirmed, "Live diagnostics", _devChannelConfirmed
                ? "Connected; new events report live"
                : "Not confirmed; events are still kept on disk"));
            body.Append(StatusLine(!IsOrgOutboundDegraded(), "Org output", orgOutput));

            body.Append("\n").Append(StatusSection("City cloak"));
            body.Append(StatusLine(_status != CloakStatus.Unknown, "Cloak", cloak));
            body.Append(StatusLine(true, "Recovery", recovery));

            body.Append("\n").Append(StatusSection("Workers"));
            body.Append(StatusLine(flipper.IsUsable, "Flipper", flipper.PublicText + " - " + flipper.Detail));
            body.Append(StatusLine(buddies.IsUsable, "Buddies", buddies.PublicText + " - " + buddies.Detail));
            body.Append("  <font color='").Append(ColorMuted).Append("'>")
                .Append(EscapeBlobText(buddyActivity)).Append("</font>\n");

            body.Append("\n").Append(StatusSection("City Bankers"));
            body.Append(bankers.Blob);

            body.Append("\n").Append(StatusSection("Current operations"));
            body.Append(StatusLine(true, "Raid", raid, true));
            body.Append(StatusLine(true, "Alts", alts));
            body.Append(StatusLine(true, "Members", membership));

            return body.ToString();
        }

        private string GetBuddyActivitySummary()
        {
            var request = new WorkerRequest
            {
                Id = Guid.NewGuid().ToString("N"),
                Command = "positions"
            };

            try
            {
                WorkerResponse response = SendWorkerRequest(
                    BuddiesComponentName,
                    request,
                    WorkerRequestMinimumTimeoutMs);

                if (!response.Ok)
                    return "Position inventory failed: " + (response.Message ?? "unknown failure") + ".";

                List<BuddyPositionSnapshot> positions =
                    response.Positions ?? new List<BuddyPositionSnapshot>();
                DateTime now = DateTime.UtcNow;
                int reporting = positions.Count(HasPositionReport);
                int fresh = positions.Count(position => IsFreshPositionReport(position, now));
                int inPlay = positions.Count(position => position.InPlay);
                int dead = positions.Count(position => position.Dead);
                return positions.Count + " active; " + reporting + " reporting; " +
                       fresh + " fresh; " + inPlay + " in play; " + dead + " dead.";
            }
            catch (Exception ex)
            {
                return "Position inventory unavailable: " + ex.Message + ".";
            }
        }

        private string BuildMembershipStatusForBlob()
        {
            lock (_membershipSync)
            {
                string sourceAge = _membershipLastSuccessfulFetchUtc.HasValue
                    ? FormatDuration(DateTime.UtcNow - _membershipLastSuccessfulFetchUtc.Value) + " ago"
                    : "never";
                string fetch = _membershipFetchInFlight ? ", refresh in progress" : string.Empty;
                return _officialMembers.Count + " official, " +
                       _permanentMembers.Count + " permanent, " +
                       _liveAddedMembers.Count + " live-added, " +
                       _liveRemovedMembers.Count + " live-removed; roster fetched " +
                       sourceAge + fetch;
            }
        }

        private string BuildStatusHeading()
        {
            string local = BuildIdentity.GetComponents().First(build => build.Name == "CityDwellers").Loaded ?? "unknown";
            RepositoryUpdateSnapshot update = RepositoryUpdates.Read();
            string online = update.LatestRevision ?? (update.State == "checking" ? "checking" : "unknown");
            return "<font color='" + ColorTitle + "'><b>City Dwellers Status</b></font> - " +
                BuildRevisionForBlob(local, update.State == "outdated") + " - " +
                BuildRevisionForBlob(online, update.State == "unavailable");
        }

        private string BuildRevisionForBlob(string revision, bool differs)
        {
            string color = revision == "checking" ? ColorCommand :
                !BuildIdentity.IsKnown(revision) ? ColorBad :
                differs || revision.EndsWith("-modified", StringComparison.Ordinal) ? ColorWarn : ColorGood;
            return "<font color='" + color + "'>" +
                EscapeBlobText(BuildIdentity.ShortRevision(revision)) + "</font>";
        }

        private void ReplyWithCloakHistory(ReplyTarget target, string summary, string city = "AP")
        {
            var body = new StringBuilder();
            // A private fallback must contain the observed state, not just its history.
            body.Append(summary).Append("\n\n");
            List<CloakEventRecord> events = LoadRecentCloakEvents(25, true, city);
            foreach (CloakEventRecord record in events)
            {
                string actor = string.IsNullOrWhiteSpace(record.Actor) ? "Unknown" : record.Actor;
                bool enabled = record.NewStatus == CloakStatus.Enabled;
                body.Append("<font color='").Append(ColorCommand).Append("'>")
                    .Append(UtcTimestamp.Normalize(record.OccurredUtc).ToString(
                        "dd-MMM-yyyy HH:mm 'UTC'", CultureInfo.InvariantCulture))
                    .Append("</font> - <font color='").Append(ColorTitle).Append("'>")
                    .Append(EscapeBlobText(actor))
                    .Append("</font> ")
                    .Append(city != "AP" && record.EventType == "flipper_observation" ? "observed " : "")
                    .Append("<font color='").Append(enabled ? ColorGood : ColorBad)
                    .Append("'>").Append(enabled ? "enabled" : "disabled")
                    .Append("</font> cloak\n");
            }
            if (events.Count == 0)
                body.Append("No cloak changes have been observed yet.");

            string title = city + " Cloak History";
            int reserve = Encoding.UTF8.GetByteCount(
                CityBankers.Shared.CityBankersChatPalette.StyleMarkup(summary + " "));
            foreach (string link in BuildBlobLinks(target, title, title, body.ToString(), reservedBytes: reserve))
            {
                string response = summary + " " + link;
                if (target.IsOrg && Encoding.UTF8.GetByteCount(
                    CityBankers.Shared.CityBankersChatPalette.StyleMarkup(response)) > CurrentOrgBlobPageSize())
                {
                    // An explicitly tiny org limit may not fit even summary + link.
                    // Keep the status public and send its compact history link separately.
                    string plain = System.Text.RegularExpressions.Regex.Replace(summary, "<[^>]*>", string.Empty);
                    Reply(target, CityBankers.Shared.CityBankersChatPalette.WhiteBaseMarkup(plain));
                    Reply(target, link);
                }
                else Reply(target, response);
            }
        }

        private string BuildCloakHistoryForBlob(int limit)
        {
            List<CloakEventRecord> events = LoadRecentCloakEvents(limit);
            var body = new StringBuilder();
            body.Append("  <font color='").Append(ColorTitle)
                .Append("'>Recent cloak history</font>\n");

            if (events.Count == 0)
            {
                body.Append("    <font color='").Append(ColorMuted)
                    .Append("'>No cloak events have been recorded yet.</font>\n");
                return body.ToString();
            }

            foreach (CloakEventRecord record in events)
            {
                string actor = string.IsNullOrWhiteSpace(record.Actor)
                    ? "system"
                    : record.Actor;
                string color = record.NewStatus == CloakStatus.Enabled
                    ? ColorGood
                    : record.NewStatus == CloakStatus.Disabled
                        ? ColorWarn
                        : ColorMuted;
                body.Append("    <font color='").Append(color).Append("'>")
                    .Append(EscapeBlobText(record.NewStatus.ToString()))
                    .Append("</font> ")
                    .Append(EscapeBlobText(record.OccurredUtc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture)))
                    .Append(" by ")
                    .Append(EscapeBlobText(actor))
                    .Append(" <font color='").Append(ColorMuted).Append("'>(")
                    .Append(EscapeBlobText(record.Source ?? record.EventType ?? "unknown"))
                    .Append(")</font>\n");
            }

            return body.ToString();
        }

        private List<CloakEventRecord> LoadRecentCloakEvents(int limit, bool announcementsOnly = false, string city = "AP")
        {
            return ManagerMemory.Current.ReadCloakEvents(ManagerAccounting.TransactionId)
                .Where(record => city == "AP" ? !IsAllianceCloakEvent(record) :
                    string.Equals(record.Source, AllianceCloakSource + city, StringComparison.OrdinalIgnoreCase))
                .Select(record => Newtonsoft.Json.Linq.JObject.FromObject(record).ToObject<CloakEventRecord>())
                .Where(record => !announcementsOnly || city != "AP" ||
                    (record.EventType == "cloak_on_announcement" && record.NewStatus == CloakStatus.Enabled) ||
                    (record.EventType == "cloak_off_announcement" && record.NewStatus == CloakStatus.Disabled))
                .OrderByDescending(record => record.OccurredUtc).Take(Math.Max(0, limit)).ToList();
        }

        private string StatusSection(string title)
        {
            return "<font color='" + ColorTitle + "'><b>" +
                   EscapeBlobText(title) + "</b></font>\n";
        }

        private string StatusLine(bool good, string label, string detail, bool detailIsMarkup = false)
        {
            string color = good ? ColorGood : ColorWarn;
            return "  <font color='" + color + "'>" + (good ? "OK" : "WAIT") + "</font> " +
                   "<font color='" + ColorText + "'>" +
                   EscapeBlobText(label) + ":</font> " +
                   CityBankers.Shared.CityBankersChatPalette.StyleMarkup(detailIsMarkup ? detail : EscapeBlobText(detail)) + "\n";
        }

        private void BeginDiagnosticDump(
            string senderName,
            string[] parts,
            ReplyTarget target)
        {
            if (parts.Length == 2)
            {
                Reply(target, "Automatic incident archives were removed. Use #dump or the runtime log.");
                return;
            }
            if (parts.Length != 1)
            {
                Reply(target, Usage(target, "dump"));
                return;
            }

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string directory = Path.Combine(_dataDir, "diagnostic-dumps");
                    string filename =
                        "apcmanager-dump-" +
                        DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") +
                        ".log";
                    string path = Path.Combine(directory, filename);

                    RecordDiagnostic("DUMP requested by " + senderName + ".");

                    var header = new StringBuilder();
                    header.AppendLine("City Dwellers Manager diagnostic dump");
                    foreach (string build in BuildIdentity.DescribeComponents(true))
                        header.AppendLine("Build: " + build);
                    header.AppendLine("RepositoryUpdate: " + JsonConvert.SerializeObject(RepositoryUpdates.Read()));
                    header.AppendLine("CreatedUtc: " + DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    header.AppendLine("RequestedBy: " + senderName);
                    header.AppendLine("ManagerStartedUtc: " + _managerStartedUtc.ToString("O", CultureInfo.InvariantCulture));
                    header.AppendLine("ManagerUptime: " + FormatDuration(_managerUptime.Elapsed));
                    header.AppendLine("Cloak: " + BuildCloakStatusSummary());
                    header.AppendLine("Raid: " + BuildRaidStatusSummary());
                    header.AppendLine("Alts: " + BuildAltStatusSummary());
                    header.AppendLine("Membership: " + BuildMembershipStatusForBlob());
                    header.AppendLine("OrgOutput: " + BuildOrgOutboundStatusSummary());
                    header.AppendLine();
                    header.AppendLine("Diagnostic log (latest 10,000 lines; complete history remains in MySQL):");

                    lock (_devSync)
                    {
                        if (DiskFiles.Exists(_diagnosticLogPath))
                            foreach (string line in DiskFiles.ReadTailLines(_diagnosticLogPath, 10000))
                                header.AppendLine(line);
                        else
                            foreach (string line in _diagnosticHistory)
                                header.AppendLine(line);
                        DiskFiles.WriteAllText(path, header.ToString());
                    }

                    Logger.Warning("Manager diagnostic dump created: " + path);
                    string body =
                        HelpHeader(
                            "Diagnostic dump created",
                            "Manager state and the latest 10,000 diagnostic lines were saved in MySQL.") +
                        "<font color='" + ColorTitle + "'>SQL record key</font>\n" +
                        EscapeBlobText(path) + "\n\n" +
                        "<font color='" + ColorMuted + "'>The live guest feed continues with new events only. No backlog was sent to chat.</font>";
                    Reply(target, BuildBlobLinks(target, "Diagnostic Dump", "Open dump details", body));
                }
                catch (Exception ex)
                {
                    Logger.Error("Unable to create Manager diagnostic dump: " + ex);
                    Reply(target, "Diagnostic dump failed: " + ex.Message);
                }
            });
        }

        private List<string> BuildBlobLinks(
            ReplyTarget target,
            string title,
            string label,
            string content,
            string headingMarkup = null,
            string linkColor = null,
            int reservedBytes = 0)
        {
            if (target.IsOrg)
                return BuildOrgBlobPreview(target, title, label, content, headingMarkup, reservedBytes);

            int envelope = BlobEnvelope(title, label, headingMarkup);
            List<string> pages = PaginateBlob(content, Math.Max(256, BlobPageSize(target) - envelope - reservedBytes));
            return pages.Select((page, index) => RenderBlobPage(title, label, page,
                headingMarkup, index, pages.Count, null, linkColor)).ToList();
        }

        private int BlobEnvelope(string title, string label, string headingMarkup)
        {
            return Encoding.UTF8.GetByteCount(EscapeTextUri(title ?? string.Empty)) +
                Encoding.UTF8.GetByteCount(EscapeBlobText(label ?? string.Empty)) +
                Encoding.UTF8.GetByteCount(EscapeTextUri(headingMarkup ?? string.Empty)) + 512;
        }

        private string RenderBlobPage(string title, string label, string page,
            string headingMarkup, int index, int count, string navigation, string linkColor = null)
        {
            string suffix = count == 1 ? string.Empty : " - Page " + (index + 1) + "/" + count;
            string heading = headingMarkup ??
                ("<font color='" + ColorTitle + "'><b>" + EscapeBlobText(title + suffix) + "</b></font>");
            if (headingMarkup != null) heading += linkColor == null ? suffix :
                "<font color='" + CityBankers.Shared.CityBankersChatPalette.ActivityTextHex + "'>" + suffix + "</font>";
            string payload = heading + "\n\n" +
                CityBankers.Shared.CityBankersChatPalette.WhiteBaseMarkup(page) +
                (string.IsNullOrEmpty(navigation) ? string.Empty : "\n\n" + navigation);
            string pageLabel = label + (count == 1 ? string.Empty : " " + (index + 1) + "/" + count);
            return "<a href=\"text://" + EscapeTextUri(payload) + "\">" +
                "<font color='" + (linkColor ?? ColorCommand) + "'>[" + EscapeBlobText(pageLabel) + "]</font></a>";
        }

        private int BlobPageSize(ReplyTarget target)
        {
            if (target.IsOrg)
                return CurrentOrgBlobPageSize();
            if (target.IsGuest)
                return GuestBlobPageSize;
            return TellBlobPageSize;
        }

        private List<string> PaginateBlob(string content, int maxLength)
        {
            var pages = new List<string>();
            var page = new StringBuilder();
            int pageBytes = 0;
            // Page only between complete rows, never inside a link or font tag.
            foreach (string line in (content ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                int lineBytes = Encoding.UTF8.GetByteCount(EscapeTextUri(line)) + 1;
                if (lineBytes > maxLength)
                    throw new InvalidOperationException("A blob row exceeds the channel page budget.");
                if (pageBytes + lineBytes > maxLength && page.Length > 0)
                {
                    pages.Add(page.ToString().Trim());
                    page.Clear();
                    pageBytes = 0;
                }
                page.Append(line).Append('\n');
                pageBytes += lineBytes;
            }
            if (page.Length > 0 || pages.Count == 0) pages.Add(page.ToString().Trim());
            return pages;
        }

        private static string EscapeTextUri(string value)
        {
            return (value ?? string.Empty)
                .Replace("\"", "&quot;");
        }

        private static string EscapeHref(string value)
        {
            return (value ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("'", "&#39;")
                .Replace("\"", "&quot;");
        }

        private static string EscapeBlobText(string value)
        {
            return (value ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }
    }
}
