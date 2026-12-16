using System;
using System.Net;
namespace NautaReconnect {
    public enum Light { Gray, Green, Yellow, Red }
    public sealed class Status {
        public Light Light;
        public string Message;
        public string Detail;
        public DateTime Time = DateTime.Now;
        public Status(Light light, string message, string detail) { Light=light; Message=message; Detail=detail; }
    }
    public sealed class AppSettings {
        public string Username = "";
        public string ProtectedPassword = "";
        public int IndicatorX = -1, IndicatorY = -1;
        public int IntervalSeconds = 15;
        public string LastPortalIp = "10.180.0.30";
        public bool AutoLoginEnabled = true;
        public bool StartWithWindows = true;
        public bool IndicatorPinned = false;
        public string ProtectedSession = "";
        public bool ConfirmLogout = true;
        public int AlertMask = 15;
        public int ReserveMinutes;
        public int IdleMinutes;
        public bool MeasureLoss=true;
    }
    public sealed class NetworkLink {
        public string Name;
        public int Index;
        public IPAddress LocalIp, Gateway;
    }
    public interface IController {
        AppSettings Settings { get; }
        Status Current { get; }
        bool Running { get; }
        Telemetry Metrics {get;}
        event EventHandler StatusChanged;
        event EventHandler MetricsChanged;
        event Action<string> TimeNotice;
        void ConfigureTime(int alerts,int reserve);
        void ConfigureIdle(int minutes);
        void SetLossMonitoring(bool enabled);
        string OutageReport();
        void ResumeFromSleep();
        void SetAutoLogin(bool enabled);
        void Start(); void Pause(); void CheckNow();
        void SaveAccount(string user,string password); void SaveSettings();
        void ClearAccount(); void Shutdown();
        void ImportSessionFile(string path);
        void Logout();
        DateTime? ScheduledLogout {get;}
        void ScheduleLogout(DateTime? localTime);
    }
    public sealed class Telemetry {
        public DateTime ServiceStartedUtc=DateTime.MinValue;
        public int ConnectionDrops,ConnectionRecoveries,AutoLoginAttempts,AutoLoginSuccesses;
        public double DownloadBytesPerSecond,UploadBytesPerSecond;
        public TimeSpan? Remaining;
        public decimal? Credit;
        public DateTime AccountCheckedUtc=DateTime.MinValue;
        public string AccountNote="Consultando tiempo…";
        public bool RatesReady;
        public int? LatencyMs;
        public string LatencyHost;
        public int LossSamples,LostPackets;
        public bool LossDisabled,EchoUnavailable;
        public string LossText{get{
            return LossDisabled||EchoUnavailable||LossSamples<5||LostPackets==LossSamples?"—":Math.Round(100.0*LostPackets/LossSamples,MidpointRounding.AwayFromZero)+" %";
        }}
        public string QualityTip{get{
            if(!LatencyMs.HasValue)return "Sin medición de conexión vigente.";
            string tcp="Latencia TCP a "+LatencyHost+".";
            if(LossDisabled)return tcp+" Medición ICMP desactivada.";
            if(EchoUnavailable)return tcp+" Medición ICMP no disponible.";
            if(LossSamples<5)return tcp+" Reuniendo muestras ICMP ("+LossSamples+"/5).";
            if(LostPackets==LossSamples)return tcp+" Sin respuestas ICMP. El destino o la red podrían filtrar los pings.";
            return tcp+" Pérdida ICMP estimada: "+LostPackets+" de "+LossSamples+" sin respuesta en 1,5 s.";
        }}
        public Telemetry Copy(){return (Telemetry)MemberwiseClone();}
    }
}
