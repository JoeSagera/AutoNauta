using System;
using System.Net;
using System.Net.NetworkInformation;

namespace NautaReconnect {
    // Engine holds metricsGate except during the actual echo. A new window
    // invalidates any reply still in flight from a previous route.
    internal sealed class LossMonitor {
        const int Capacity=20;
        readonly bool[] missed=new bool[Capacity];
        int cursor,link;
        IPAddress target;
        double next;
        internal int Generation{get;private set;}
        internal void Reset(Telemetry data){
            Generation++;target=null;cursor=0;
            data.LossSamples=data.LostPackets=0;data.EchoUnavailable=false;
        }
        internal void Select(ConnectionCheck check,Telemetry data){
            if(check.ProbeAddress==null||!check.ProbeAddress.Equals(target)||link!=check.Interface.Index){
                Reset(data);target=check.ProbeAddress;link=check.Interface.Index;
            }
        }
        internal IPAddress Take(double now){
            if(target==null||now<next)return null;
            next=now+5;
            return target;
        }
        internal void Record(int generation,bool? success,Telemetry data){
            if(generation!=Generation||target==null)return;
            data.EchoUnavailable=!success.HasValue;
            if(!success.HasValue)return;
            if(data.LossSamples<Capacity)data.LossSamples++;
            else if(missed[cursor])data.LostPackets--;
            missed[cursor]=!success.Value;
            if(missed[cursor])data.LostPackets++;
            cursor=(cursor+1)%Capacity;
        }
        internal static bool? Echo(IPAddress address){
            using(var ping=new Ping()){
                var status=ping.Send(address,1500,new byte[8]).Status;
                if(status==IPStatus.Success)return true;
                if(status==IPStatus.TimedOut)return false;
                return null;
            }
        }
    }
}
