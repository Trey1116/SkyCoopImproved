namespace SkyCoop
{
    /// <summary>
    /// Naming and lookup of the client's local character saves. Has no game types in it, so it can be tested without the game.
    /// </summary>
    public static class SaveLabels
    {
        public const int NotFound = -1;

        public readonly struct Entry
        {
            public readonly string Name;
            public readonly long Timestamp;

            public Entry(string name, long timestamp)
            {
                Name = name ?? "";
                Timestamp = timestamp;
            }
        }

        public static string Build(string serverName, int seed)
        {
            return $"{serverName}_{seed}";
        }

        /// <summary>
        /// Finds the save that belongs to the server. A full name match wins, the newest one if there are several.
        /// Otherwise (server was renamed) a save with the same seed is used, but only when there is exactly one.
        /// </summary>
        public static int Find(IReadOnlyList<Entry> saves, string serverName, int seed)
        {
            // The game stores sandbox names in capitals, so case can't be compared.
            string label = Build(serverName, seed);
            string seedSuffix = $"_{seed}";

            int exact = NotFound;
            int sameSeed = NotFound;
            int sameSeedCount = 0;

            for (int i = 0; i < saves.Count; i++)
            {
                if (saves[i].Name.Equals(label, StringComparison.OrdinalIgnoreCase))
                {
                    if (exact == NotFound || saves[i].Timestamp > saves[exact].Timestamp)
                    {
                        exact = i;
                    }
                }
                else if (saves[i].Name.EndsWith(seedSuffix, StringComparison.Ordinal))
                {
                    sameSeed = i;
                    sameSeedCount++;
                }
            }

            if (exact != NotFound)
            {
                return exact;
            }
            return sameSeedCount == 1 ? sameSeed : NotFound;
        }
    }
}
