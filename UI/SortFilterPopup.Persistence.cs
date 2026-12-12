using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace DuplicantStatusBar.UI
{
    internal static partial class SortFilterPopup
    {
        private const string ColonyFilters = "DSB_ColonyHiddenIds";
        private const string RoleFilters = "DSB_HiddenRolesV2";
        private static string colony;

        internal static void EnsureColonyFilters()
        {
            if (colony != null || SaveLoader.Instance == null || Components.LiveMinionIdentities.Count == 0)
                return;

            var info = SaveLoader.Instance.GameInfo;
            if (info.colonyGuid == Guid.Empty && string.IsNullOrEmpty(info.baseName)) return;
            colony = SaveGame.GetSaveUniqueID(info);
            HiddenDupes.Clear();
            var saved = Read<Dictionary<string, int[]>>(ColonyFilters);
            if (saved != null && saved.TryGetValue(colony, out var ids) && ids != null)
                HiddenDupes.UnionWith(ids);

            // The old, global name list has no colony identifier. Consume it
            // once. Only unambiguous names across the whole cluster are safe.
            string old = PlayerPrefs.GetString(PREFS_KEY, "");
            if (old.Length == 0) return;
            var candidates = new Dictionary<string, int>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            foreach (var dupe in Components.LiveMinionIdentities.Items)
            {
                if (dupe == null) continue;
                string name = dupe.gameObject.GetProperName();
                if (string.IsNullOrEmpty(name)) continue;
                // A comma was also the old delimiter. Do not accidentally hide
                // an unrelated dupe named after one half of a longer name.
                if (name.Contains(",") && ("," + old + ",").Contains("," + name + ","))
                    ambiguous.UnionWith(name.Split(','));
                var prefab = dupe.GetComponent<KPrefabID>();
                candidates[name] = candidates.ContainsKey(name) || prefab == null ? -1 : prefab.InstanceID;
            }
            foreach (string name in old.Split(','))
                if (!ambiguous.Contains(name) && candidates.TryGetValue(name, out int id) && id >= 0)
                    HiddenDupes.Add(id);
            SaveHiddenDupes();
            PlayerPrefs.Save();
        }

        private static T Read<T>(string key) where T : class
        {
            string saved = PlayerPrefs.GetString(key, "");
            if (saved.Length == 0) return null;
            try { return JsonConvert.DeserializeObject<T>(saved); }
            catch (JsonException ex)
            {
                Core.DSBLog.Log("Filter", $"Invalid {key}: {ex.Message}");
                return null;
            }
        }

        private static void SaveHiddenDupes()
        {
            if (colony == null) return;
            var saved = Read<Dictionary<string, int[]>>(ColonyFilters) ?? new Dictionary<string, int[]>();
            if (HiddenDupes.Count == 0) saved.Remove(colony);
            else
            {
                var ids = new int[HiddenDupes.Count];
                HiddenDupes.CopyTo(ids);
                saved[colony] = ids;
            }
            if (saved.Count == 0) PlayerPrefs.DeleteKey(ColonyFilters);
            else PlayerPrefs.SetString(ColonyFilters, JsonConvert.SerializeObject(saved));
            PlayerPrefs.DeleteKey(PREFS_KEY);
        }

        private static void SaveSmartFilters()
        {
            PlayerPrefs.SetInt(PREFS_ALERTS, AlertsOnly ? 1 : 0);
            PlayerPrefs.SetInt(PREFS_STRESSED, StressedOnly ? 1 : 0);
            // An array containing the empty hat ID represents No Specialization.
            if (HiddenRoles.Count == 0) PlayerPrefs.DeleteKey(RoleFilters);
            else PlayerPrefs.SetString(RoleFilters, JsonConvert.SerializeObject(HiddenRoles));
            PlayerPrefs.DeleteKey(PREFS_ROLES);
            PlayerPrefs.Save();
        }

        private static void LoadSmartFilters()
        {
            AlertsOnly = PlayerPrefs.GetInt(PREFS_ALERTS, 0) == 1;
            StressedOnly = PlayerPrefs.GetInt(PREFS_STRESSED, 0) == 1;
            HiddenRoles.Clear();
            var roles = Read<string[]>(RoleFilters);
            if (roles != null) HiddenRoles.UnionWith(roles);
            else
            {
                string legacy = PlayerPrefs.GetString(PREFS_ROLES, "");
                if (legacy.Length > 0) HiddenRoles.UnionWith(legacy.Split(','));
            }
        }

        public static void ResetFilters()
        {
            HiddenDupes.Clear();
            HiddenRoles.Clear();
            AlertsOnly = false;
            StressedOnly = false;
            PlayerPrefs.DeleteKey(ColonyFilters);
            PlayerPrefs.DeleteKey(RoleFilters);
        }
    }
}
