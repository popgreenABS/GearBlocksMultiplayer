using System;
using System.Collections.Generic;

namespace GearBlocksMultiplayer
{
    internal static class Log
    {
        public static BepInEx.Logging.ManualLogSource Source;
        private static readonly Dictionary<string, int> _counts = new Dictionary<string, int>();

        public static void Info(string s) => Source?.LogInfo(s);
        public static void Warn(string s) => Source?.LogWarning(s);
        public static void Error(string s) => Source?.LogError(s);

        /// <summary>Logs an exception, but only the first few times for a given place so that a per-frame failure cannot flood the log.</summary>
        public static void Exception(string where, Exception e)
        {
            _counts.TryGetValue(where, out int n);
            _counts[where] = ++n;
            if (n <= 5) Source?.LogError($"{where}: {e}");
            else if (n % 1000 == 0) Source?.LogError($"{where}: {n} fois: {e.Message}");
        }
    }
}
