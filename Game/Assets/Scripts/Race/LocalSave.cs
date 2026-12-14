using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace DailyKartCup.Race
{
    /// <summary>
    /// Everything the game remembers on this device, stored in PlayerPrefs
    /// (in the browser that is IndexedDB, on desktop the registry / a plist).
    /// Keeping every key in one class means no magic strings scattered around.
    /// </summary>
    public static class LocalSave
    {
        const string Prefix = "dkc.";

        // --- Player identity (from the server) ---

        public static string PlayerId
        {
            get => PlayerPrefs.GetString(Prefix + "playerId", "");
            set => SetString("playerId", value);
        }

        public static string Token
        {
            get => PlayerPrefs.GetString(Prefix + "token", "");
            set => SetString("token", value);
        }

        public static string PlayerName
        {
            get => PlayerPrefs.GetString(Prefix + "name", "");
            set => SetString("name", value);
        }

        public static bool IsRegistered => !string.IsNullOrEmpty(Token);

        /// <summary>True once the player chose "play offline", so we stop asking for a name.</summary>
        public static bool ChoseOffline
        {
            get => PlayerPrefs.GetInt(Prefix + "offline", 0) == 1;
            set { PlayerPrefs.SetInt(Prefix + "offline", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        public static bool ShowGhosts
        {
            get => PlayerPrefs.GetInt(Prefix + "ghosts", 1) == 1;
            set { PlayerPrefs.SetInt(Prefix + "ghosts", value ? 1 : 0); PlayerPrefs.Save(); }
        }

        // --- Friend groups (invite codes) ---

        public static List<string> GroupCodes
        {
            get => PlayerPrefs.GetString(Prefix + "groups", "")
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            set => SetString("groups", string.Join(",", value.Distinct()));
        }

        public static void AddGroup(string code)
        {
            var codes = GroupCodes;
            if (!codes.Contains(code)) codes.Insert(0, code);
            GroupCodes = codes;
        }

        // --- Personal best for a day ---

        public static bool TryGetBest(string dateKey, out int frames, out int[] splits, out string ghostBase64)
        {
            frames = PlayerPrefs.GetInt(Prefix + "best." + dateKey + ".frames", 0);
            ghostBase64 = PlayerPrefs.GetString(Prefix + "best." + dateKey + ".ghost", "");
            splits = PlayerPrefs.GetString(Prefix + "best." + dateKey + ".splits", "")
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(int.Parse).ToArray();
            return frames > 0;
        }

        public static void SaveBest(string dateKey, int frames, int[] splits, string ghostBase64)
        {
            PlayerPrefs.SetInt(Prefix + "best." + dateKey + ".frames", frames);
            PlayerPrefs.SetString(Prefix + "best." + dateKey + ".splits", string.Join(",", splits));
            PlayerPrefs.SetString(Prefix + "best." + dateKey + ".ghost", ghostBase64);
            PlayerPrefs.SetString(Prefix + "lastBestDay", dateKey);
            PlayerPrefs.Save();
        }

        /// <summary>Remove yesterday's ghost so storage doesn't grow forever (browsers limit it).</summary>
        public static void ForgetOtherDays(string todayKey)
        {
            string last = PlayerPrefs.GetString(Prefix + "lastBestDay", "");
            if (string.IsNullOrEmpty(last) || last == todayKey) return;
            PlayerPrefs.DeleteKey(Prefix + "best." + last + ".ghost");
            PlayerPrefs.Save();
        }

        static void SetString(string key, string value)
        {
            PlayerPrefs.SetString(Prefix + key, value ?? "");
            PlayerPrefs.Save();
        }
    }
}
