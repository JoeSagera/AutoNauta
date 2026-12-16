using System;

namespace NautaReconnect {
    // Bits follow this fixed order in config.json. Only confirmed readings
    // advance the thresholds. A top-up re-arms the levels it exceeds.
    internal sealed class TimePolicy {
        internal static readonly int[] Minutes={60,30,15,5};
        int notified;

        internal static bool ValidReserve(int minutes){
            return minutes==0||Array.IndexOf(Minutes,minutes)>=0;
        }
        internal void Reset(){notified=0;}
        internal bool ShouldNotify(TimeSpan remaining,int enabled){
            int reached=0;
            for(int i=0;i<Minutes.Length;i++)
                if(remaining<=TimeSpan.FromMinutes(Minutes[i]))reached|=1<<i;
            int active=reached&enabled;
            bool notify=(active&~notified)!=0;
            notified=active;
            return notify;
        }
        internal static bool AtReserve(TimeSpan remaining,int minutes){
            return minutes>0&&ValidReserve(minutes)&&remaining<=TimeSpan.FromMinutes(minutes);
        }
    }
}
