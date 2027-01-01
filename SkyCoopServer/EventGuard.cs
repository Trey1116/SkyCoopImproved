namespace SkyCoopServer
{
    // PollEvents takes every waiting network event off its list before it runs the first one.
    // An exception in one handler would therefore throw away all the events after it, reliable ones included.
    public static class EventGuard
    {
        static readonly Dictionary<string, int> s_Counts = new Dictionary<string, int>();

        // The message to log, or null. Something that fails every frame is only written down the 1st, 10th, 100th... time.
        public static string Describe(string What, Exception Error)
        {
            int Count;
            lock (s_Counts) // Voice polls from its own thread
            {
                string Key = What + Error.GetType().Name;
                s_Counts.TryGetValue(Key, out Count);
                s_Counts[Key] = ++Count;
            }

            for (int i = Count; i >= 1; i /= 10)
            {
                if (i == 1)
                {
                    return $"{What} failed (x{Count}): {Error}";
                }
                if (i % 10 != 0)
                {
                    break;
                }
            }
            return null;
        }

        public static string PacketName(int PacketID)
        {
            return $"Packet {(Packet.Type)PacketID}";
        }

        public static void Report(string What, Exception Error)
        {
            string Message = Describe(What, Error);
            if (Message != null)
            {
                Logger.Log(ConsoleColor.Red, "[Server] " + Message);
            }
        }
    }
}
