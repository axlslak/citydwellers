using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AOSharp.Clientless;
using AOSharp.Common.GameData;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

namespace ToonDump
{
    internal sealed class Snapshot
    {
        private readonly LocalPlayer player;
        private readonly StringBuilder output = new StringBuilder();

        private Snapshot(LocalPlayer player) { this.player = player; }

        public static string Render(LocalPlayer player, FullCharacterMessage login)
        {
            var report = new Snapshot(player);
            report.Line("{0}  |  Rubi-Ka  |  ID {1}  |  {2:u}", player.Name, player.Identity.Instance, DateTime.UtcNow);
            report.Skills();
            report.Section("Character");
            report.Line("Level {0}   Profession {1}   Side {2}   Org {3}", player.Level,
                player.Profession, player.Side, player.OrgName ?? "-");
            report.Line("Specialization (stat 182): {0}", report.Raw((Stat)182));
            report.Nanos();
            report.Items(login);
            report.Stats(login);
            return report.output.ToString();
        }

        private void Line(string format, params object[] args) => output.AppendFormat(format, args).AppendLine();
        private void Section(string title) => output.AppendLine().Append("[").Append(title).AppendLine("]");

        private string Raw(Stat stat)
        {
            // The generic overload reads the stored value without equipment, buffs or trickle.
            try { return ((StatHolder)player).GetStat<int>(stat).ToString(); }
            catch (KeyNotFoundException) { return "-"; }
        }

        private string Cell(int id, string label)
        {
            string calculated = "-";
            try
            {
                if (player.TryGetStat((Stat)id, out int value)) calculated = value.ToString();
            }
            catch (KeyNotFoundException) { } // Missing ability used by the trickle calculation.
            return string.Format("{0,-23} {1,5} / {2,5}", label, Raw((Stat)id), calculated);
        }

        private void Row(int left, string label, int right = 0, string other = null)
        {
            output.Append(Cell(left, label));
            if (other != null) output.Append("    ").Append(Cell(right, other));
            output.AppendLine();
        }

        private void Skills()
        {
            Line("Values: raw / Clientless estimate    (- = unavailable)");
            Section("Abilities");
            Row(16, "Strength", 17, "Agility");
            Row(18, "Stamina", 19, "Intelligence");
            Row(20, "Sense", 21, "Psychic");

            Section("Body");
            Row(100, "Martial Arts", 142, "Brawling");
            Row(144, "Dimach", 143, "Riposte");
            Row(137, "Adventuring", 138, "Swimming");
            Row(152, "Body Dev", 132, "Nano Pool");

            Section("Melee");
            Row(102, "1h Blunt", 103, "1h Edged");
            Row(106, "Piercing", 107, "2h Blunt");
            Row(105, "2h Edged", 104, "Melee Energy");
            Row(145, "Parry", 146, "Sneak Attack");
            Row(101, "Multi Melee", 147, "Fast Attack");

            Section("Misc Weapons");
            Row(108, "Sharp Objects", 109, "Grenade");
            Row(110, "Heavy Weapons");

            Section("Ranged");
            Row(111, "Bow", 112, "Pistol");
            Row(116, "Assault Rifle", 114, "MG/SMG");
            Row(115, "Shotgun", 113, "Rifle");
            Row(133, "Ranged Energy", 150, "Fling Shot");
            Row(151, "Aimed Shot", 148, "Burst");
            Row(167, "Full Auto", 121, "Bow Special Attack");
            Row(134, "Multi Ranged");

            Section("Speed");
            Row(118, "Melee Init", 119, "Ranged Init");
            Row(120, "Physical Init", 149, "NanoC Init");
            Row(154, "Dodge-Rng", 155, "Evade-ClsC");
            Row(153, "Duck-Exp", 168, "Nano Resist");
            Row(156, "Run Speed");

            Section("Trade & Repair");
            Row(125, "Mechanical Engineering", 126, "Electrical Engineering");
            Row(157, "Quantum FT", 158, "Weapon Smithing");
            Row(159, "Pharma Tech", 160, "Nano Programming");
            Row(161, "Computer Literacy", 162, "Psychology");
            Row(163, "Chemistry", 141, "Tutoring");

            Section("Nano & Aiding");
            Row(127, "Matter Metam", 128, "Bio Metam");
            Row(129, "Psycho Mod", 130, "Matter Creation");
            Row(131, "Time & Space", 122, "Sensory Impr");
            Row(123, "First Aid", 124, "Treatment");

            Section("Spying");
            Row(164, "Concealment", 165, "Breaking & Entry");
            Row(135, "Trap Disarm", 136, "Perception");

            Section("Navigation");
            Row(139, "Vehicle Air", 166, "Vehicle Ground");
            Row(117, "Vehicle Water", 140, "Map Navigation");
        }

        private void Nanos()
        {
            Section("Active buffs: " + player.Buffs.Count);
            foreach (var buff in player.Buffs.OrderBy(b => b.NanoItem?.Name).ThenBy(b => b.Id))
            {
                double? seconds = buff.Cooldown?.RemainingTime;
                Line("{0,7}  {1,9}  {2}", buff.Id,
                    seconds > 0 ? Math.Ceiling(seconds.Value).ToString("0") + "s" : "-",
                    buff.NanoItem?.Name ?? "(unknown nano)");
            }

            Section("Uploaded nanos: " + player.SpellList.Length);
            foreach (int id in player.SpellList.OrderBy(n => n))
            {
                string name = ItemData.Find(id, out NanoItem nano) ? nano?.Name : null;
                Line("{0,7}  {1}", id, name ?? "(unknown nano)");
            }
        }

        private void Items(FullCharacterMessage login)
        {
            Section("Equipment and inventory: " + login.InventorySlots.Length);
            foreach (var slot in login.InventorySlots.OrderBy(s => s.Placement))
            {
                var item = Inventory.Items.FirstOrDefault(i => i.Slot.Instance == slot.Placement);
                string location = slot.Placement < Inventory.INVENTORY_START
                    ? ((EquipSlot)slot.Placement).ToString() : "Inventory";
                Line("{0,3}  {1,-20}  {2}  QL {3}  x{4}  AOID {5}/{6}  {7}",
                    slot.Placement, location, item?.Name ?? "(unknown item)", slot.Quality,
                    slot.Count, slot.ItemLowId, slot.ItemHighId, slot.Identity);
            }
            foreach (var bag in Inventory.Containers.Where(b => b.IsOpen || b.Items?.Count > 0))
            {
                Section("Container " + bag.Identity);
                foreach (var item in bag.Items.OrderBy(i => i.Slot.Instance))
                    Line("{0,3}  {1}  QL {2}  AOID {3}/{4}", item.Slot.Instance,
                        item.Name ?? "(unknown item)", item.Ql, item.Id, item.HighId);
            }
            Line("Only contents received at login are listed. Unopened bags and bank not scanned.");
        }

        private void Stats(FullCharacterMessage login)
        {
            if (login.Perks != null)
            {
                Section("Perks: skill ID and three raw fields");
                foreach (var perk in login.Perks)
                    Line("{0,7}  {1}  {2}  {3}", perk.SkillId, perk.Unknown1, perk.Unknown2, perk.Unknown3);
            }

            Section("FullCharacter stats: ID, name, raw value");
            foreach (var pair in login.Stats1.Concat(login.Stats2).OrderBy(s => s.Value1))
                Line("{0,5}  {1,-30}  {2}", pair.Value1, (Stat)pair.Value1, pair.Value2);

            // The SDK does not apply the compact arrays as regular player stats.
            Section("Additional raw login fields");
            if (login.Stats3 != null)
                foreach (var pair in login.Stats3) Line("Stats3  {0}  {1}", pair.Value1, pair.Value2);
            if (login.Stats4 != null)
                foreach (var pair in login.Stats4) Line("Stats4  {0}  {1}", pair.Value1, pair.Value2);
            if (login.AbsorbStats != null)
                foreach (var pair in login.AbsorbStats) Line("Absorb  {0}  {1}", pair.Value1, pair.Value2);
        }
    }
}
