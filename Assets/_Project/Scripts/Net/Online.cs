using Unity.Netcode;

namespace ZombieWaves.Net
{
    /// <summary>
    /// "Are we online, and on which side?" for the gameplay scripts. All false when playing alone:
    /// offline code must keep running exactly as if this did not exist.
    /// </summary>
    public static class Online
    {
        /// <summary>A co-op session is running (host or guest).</summary>
        public static bool Active
        {
            get { var nm = NetworkManager.Singleton; return nm != null && nm.IsListening; }
        }

        /// <summary>We joined someone else's game: the host decides about zombies, rounds and the world.</summary>
        public static bool IsGuest
        {
            get { var nm = NetworkManager.Singleton; return nm != null && nm.IsListening && !nm.IsServer; }
        }

        public static bool IsHost => Active && !IsGuest;

        /// <summary>0 = host, 1 = the player who joined.</summary>
        public static int LocalSlot => IsGuest ? 1 : 0;

        /// <summary>Clock to stamp outgoing movement with.</summary>
        public static double SendTime => NetworkManager.Singleton.LocalTime.Time;
        /// <summary>Clock to play back received movement on (movement stamped with this time has arrived by now).</summary>
        public static double ReceiveTime => NetworkManager.Singleton.ServerTime.Time;
    }
}
