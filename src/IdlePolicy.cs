using System;
using System.Runtime.InteropServices;

namespace NautaReconnect {
    internal enum IdleAction { None, Warn, Close }
    internal sealed class IdlePolicy {
        internal static readonly int[] Choices={0,15,30,60,120};
        double started;
        double? warnedAt;
        double lastIdle;
        [StructLayout(LayoutKind.Sequential)]
        struct LastInput { internal uint Size,Tick; }
        [DllImport("user32.dll")]
        static extern bool GetLastInputInfo(ref LastInput input);
        internal static double? WindowsIdleSeconds(){
            var input=new LastInput{Size=(uint)Marshal.SizeOf(typeof(LastInput))};
            if(!GetLastInputInfo(ref input))return null;
            uint elapsed=unchecked((uint)Environment.TickCount-input.Tick);
            // Ignore inconsistent timestamps instead of interpreting them as days of inactivity.
            return elapsed>Int32.MaxValue?(double?)null:elapsed/1000.0;
        }
        internal void Reset(double now){started=now;warnedAt=null;lastIdle=0;}
        internal IdleAction Evaluate(int minutes,double now,double? idle){
            if(minutes<=0||Array.IndexOf(Choices,minutes)<0||!idle.HasValue||idle.Value<0||now<started){
                Reset(now);return IdleAction.None;
            }
            double elapsed=Math.Min(now-started,idle.Value);
            if(elapsed<lastIdle)warnedAt=null;
            lastIdle=elapsed;
            if(elapsed<minutes*60-60){warnedAt=null;return IdleAction.None;}
            if(!warnedAt.HasValue){warnedAt=now;return IdleAction.Warn;}
            return elapsed>=minutes*60&&now-warnedAt.Value>=60?IdleAction.Close:IdleAction.None;
        }
    }
}
