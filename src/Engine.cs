using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace NautaReconnect {
    public sealed class Engine:IController {
        public AppSettings Settings {get;private set;}
        public Status Current {get;private set;}
        public bool Running {get{return running;}}
        public event EventHandler StatusChanged;
        public event EventHandler MetricsChanged;
        public event Action<string> TimeNotice;
        readonly TimePolicy timePolicy=new TimePolicy();
        readonly IdlePolicy idle=new IdlePolicy();
        readonly OutageHistory history;
        bool reserveReached;
        int resumeRequested;
        readonly object metricsGate=new object();
        readonly LossMonitor loss=new LossMonitor();
        bool echoPending;
        Telemetry metrics=new Telemetry();
        readonly ServiceStatistics statistics=new ServiceStatistics();
        string phase="inicio";
        bool loginAwaitingVerification;
        public Telemetry Metrics{get{lock(metricsGate)return metrics.Copy();}}
        readonly RateMonitor rates=new RateMonitor();
        readonly Timer rateTimer,logoutTimer;
        readonly object scheduleGate=new object();
        DateTime? scheduledLogoutUtc;
        bool scheduledLogoutRunning;
        int startGeneration;
        volatile bool keepLogoutStatus;
        int sampling;
        int shutdownStarted,wakeDisposed,accountCheckRequested,networkCheckRequested;
        long recoveryUntil;
        readonly object ratesGate=new object();
        DateTime nextAccountCheck=DateTime.MinValue;
        bool accountQueryBlocked;
        readonly SettingsStore store;
        readonly EngineNetwork network;
        readonly RetryPolicy retry=new RetryPolicy();
        readonly object settingsGate=new object();
        readonly object tokenGate=new object();
        readonly object cycleGate=new object();
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        readonly Thread worker;
        CancellationTokenSource cycle;
        volatile bool running,closing;
        DateTime loginSucceededUntil=DateTime.MinValue;
        public Engine(SettingsStore value,bool preview):this(value,preview,new EngineNetwork()){}
        internal Engine(SettingsStore value,bool preview,EngineNetwork services) {
            store=value;network=services;Settings=store.Load();
            metrics.LossDisabled=!Settings.MeasureLoss;
            history=new OutageHistory(store.DirectoryPath);
            if(Array.IndexOf(IdlePolicy.Choices,Settings.IdleMinutes)<0)Settings.IdleMinutes=0;
            Current=new Status(Light.Gray,"Pausado",preview?"Vista de prueba; no se realizan conexiones.":"Configura tu cuenta y pulsa Iniciar.");
            if(!preview){rates.TopologyChanged+=NetworkChanged;worker=new Thread(Loop);worker.IsBackground=true;worker.Start();rateTimer=new Timer(SampleRates,null,0,1000);logoutTimer=new Timer(ScheduleTick,null,15000,15000);}
        }
        void NetworkChanged(object sender,EventArgs args){NotifyNetworkChange();}
        public void ResumeFromSleep(){
            if(closing)return;
            lock(tokenGate){idle.Reset(network.NowSeconds());Interlocked.Exchange(ref resumeRequested,1);}
            NotifyNetworkChange();
        }
        public string OutageReport(){return history.Report(network.NowSeconds());}
        public void ConfigureIdle(int minutes){
            if(Array.IndexOf(IdlePolicy.Choices,minutes)<0)throw new ArgumentOutOfRangeException("minutes");
            lock(cycleGate){
                lock(settingsGate){
                    int old=Settings.IdleMinutes;
                    Settings.IdleMinutes=minutes;
                    try{store.Save(Settings);}catch{Settings.IdleMinutes=old;throw;}
                }
                lock(tokenGate)idle.Reset(network.NowSeconds());
            }
            Signal();
        }
        bool CheckIdle(){
            if(Settings.IdleMinutes==0)return false;
            lock(cycleGate){
                int generation;
                IdleAction action;
                lock(tokenGate){
                    if(!running||closing||resumeRequested!=0)return false;
                    generation=startGeneration;
                    action=idle.Evaluate(Settings.IdleMinutes,network.NowSeconds(),network.IdleSeconds());
                }
                if(action==IdleAction.Warn)
                    Notice("Cierre por inactividad en un minuto. Mueve el ratón o pulsa una tecla para seguir conectado.");
                if(action!=IdleAction.Close)return false;
                try{
                    if(!TryLogout(generation,true))return false;
                    Notice("Vigilancia en pausa por inactividad. "+Current.Message+".");
                }catch(Exception){Notice("Inactividad. No se confirmó el cierre. Revisa la sesión en Nauta.");}
                return true;
            }
        }
        public void ConfigureTime(int alerts,int reserve){
            if(alerts<0||alerts>15||!TimePolicy.ValidReserve(reserve))throw new ArgumentOutOfRangeException();
            lock(cycleGate)lock(settingsGate){
                int oldAlerts=Settings.AlertMask,oldReserve=Settings.ReserveMinutes;
                Settings.AlertMask=alerts;Settings.ReserveMinutes=reserve;
                try{store.Save(Settings);}
                catch{Settings.AlertMask=oldAlerts;Settings.ReserveMinutes=oldReserve;throw;}
                nextAccountCheck=DateTime.MinValue;
            }
            Signal();
        }
        void Notice(string text){
            store.Log(new Status(Light.Yellow,"Tiempo Nauta",text));
            var handler=TimeNotice;if(handler!=null)handler(text);
        }
        void ReadTime(TimeSpan remaining,bool sessionConfirmed){
            reserveReached=sessionConfirmed&&TimePolicy.AtReserve(remaining,Settings.ReserveMinutes);
            if(timePolicy.ShouldNotify(remaining,Settings.AlertMask)&&!reserveReached)
                Notice(remaining==TimeSpan.Zero?"Nauta informa que se agotó el tiempo.":"Tiempo restante confirmado por Nauta · "+RateMonitor.TimeText(remaining));
        }
        internal void NotifyNetworkChange(){
            if(closing)return;
            Networks.Addresses.Clear();
            lock(metricsGate)loss.Reset(metrics);
            lock(tokenGate){
                if(closing||!running)return;
                Interlocked.Exchange(ref networkCheckRequested,1);
                if(cycle!=null)cycle.Cancel();
            }
            Signal();
        }
        void Signal(){if(closing)return;try{wake.Set();}catch(ObjectDisposedException){}}
        void ReleaseWake(){if(Interlocked.Exchange(ref wakeDisposed,1)==0)wake.Dispose();}
        void SampleRates(object state){
            if(closing||Interlocked.Exchange(ref sampling,1)!=0)return;
            try{lock(ratesGate){if(closing)return;var sample=rates.Sample(rates.ReadCached(),RateMonitor.NowSeconds());lock(metricsGate){metrics.DownloadBytesPerSecond=sample.DownloadBytesPerSecond;metrics.UploadBytesPerSecond=sample.UploadBytesPerSecond;metrics.RatesReady=sample.RatesReady;}}SampleLoss();MetricsUpdated();}catch{}finally{Interlocked.Exchange(ref sampling,0);}
        }
        public void SetLossMonitoring(bool enabled){
            lock(settingsGate){
                bool old=Settings.MeasureLoss;
                Settings.MeasureLoss=enabled;
                try{store.Save(Settings);}catch{Settings.MeasureLoss=old;throw;}
                lock(metricsGate){metrics.LossDisabled=!enabled;loss.Reset(metrics);}
            }
            MetricsUpdated();
            if(enabled&&running)Signal();
        }
        internal void SampleLoss(){
            IPAddress address;
            int generation;
            lock(metricsGate){
                if(closing||!running||metrics.LossDisabled||echoPending||Current.Light!=Light.Green)return;
                address=loss.Take(network.NowSeconds());
                if(address==null)return;
                generation=loss.Generation;echoPending=true;
            }
            ThreadPool.QueueUserWorkItem(delegate{
                bool? reply=null;
                try{
                    lock(metricsGate)if(closing||!running||generation!=loss.Generation)return;
                    reply=network.Echo(address);
                }catch(Exception){/* ICMP may be unavailable. Never affect login or the LED. */}
                finally{
                    lock(metricsGate){
                        echoPending=false;
                        if(running&&!closing)loss.Record(generation,reply,metrics);
                    }
                }
            });
        }
        void MetricsUpdated(){var changed=MetricsChanged;if(changed!=null)changed(this,EventArgs.Empty);}
        bool Count(Func<ServiceStatistics,bool> update){bool changed;lock(metricsGate){changed=update(statistics);if(changed)statistics.Apply(metrics);}if(changed)MetricsUpdated();return changed;}
        void Drop(bool physical){
            if(Count(s=>s.Drop()))history.Begin(physical,network.NowSeconds());
        }
        void SuspendMonitoring(){
            Count(s=>s.Suspend());history.Finish(network.NowSeconds(),false,false);
        }
        void BeginRecovery(){recoveryUntil=System.Diagnostics.Stopwatch.GetTimestamp()+20L*System.Diagnostics.Stopwatch.Frequency;}
        void Connected(ConnectionCheck check){
            retry.Healthy();loginAwaitingVerification=false;loginSucceededUntil=DateTime.MinValue;
            int before;
            lock(metricsGate){
                before=statistics.AutoSuccesses;metrics.LatencyMs=check.LatencyMs;metrics.LatencyHost=check.LatencyHost;
                if(!metrics.LossDisabled)loss.Select(check,metrics);
            }
            Count(s=>s.Healthy());
            history.Finish(network.NowSeconds(),true,statistics.AutoSuccesses>before);
            MetricsUpdated();
        }
        public void SetAutoLogin(bool enabled){
            lock(tokenGate){if(cycle!=null)cycle.Cancel();}
            lock(cycleGate){lock(settingsGate){Settings.AutoLoginEnabled=enabled;store.Save(Settings);}}
            var changed=StatusChanged;if(changed!=null)changed(this,EventArgs.Empty);Signal();
        }
        void ResetAccountReading(){lock(metricsGate){metrics.Remaining=null;metrics.Credit=null;metrics.AccountCheckedUtc=DateTime.MinValue;metrics.AccountNote="Tiempo disponible al iniciar sesión con AutoNauta.";}accountQueryBlocked=false;nextAccountCheck=DateTime.MinValue;MetricsUpdated();}
        void Set(Light light,string message,string detail) {
            Status updated;
            lock(tokenGate){
                if(Thread.CurrentThread==worker && cycle!=null && (cycle.IsCancellationRequested||!running||closing))return;
                if(Current.Light==light&&Current.Message==message&&Current.Detail==detail)return;
                if(light!=Light.Green)lock(metricsGate){metrics.LatencyMs=null;metrics.LatencyHost=null;loss.Reset(metrics);}
                updated=new Status(light,message,detail);Current=updated;
            }
            store.Log(updated);
            var changed=StatusChanged;if(changed!=null)changed(this,EventArgs.Empty);
        }
        public void Start() {
            if(closing)return;
            lock(tokenGate){startGeneration++;idle.Reset(network.NowSeconds());keepLogoutStatus=false;running=true;retry.Failures=0;}
            Count(s=>s.Begin());
            Set(Light.Gray,"Comprobando conexión","Verificando Internet por la salida actual antes de acceder a Nauta.");Signal();
        }
        public void Pause() {
            keepLogoutStatus=false;
            lock(tokenGate){running=false;if(cycle!=null)cycle.Cancel();}
            lock(cycleGate){loginAwaitingVerification=false;SuspendMonitoring();}
            Set(Light.Gray,"Pausando","Se detienen los intentos. Esto no cierra una sesión Nauta ya abierta.");Signal();
        }
        public void CheckNow() { if(running){Interlocked.Exchange(ref accountCheckRequested,1);Signal();}else Set(Light.Gray,"Pausado","Pulsa Iniciar para comprobar y reconectar. Pausar no cierra la sesión Nauta."); }
        // Scheduled time is wall-clock: "close at 00:30" follows the Windows clock.
        // It lives only while AutoNauta runs; restarting the program forgets it.
        public DateTime? ScheduledLogout{get{lock(scheduleGate)return scheduledLogoutUtc.HasValue?scheduledLogoutUtc.Value.ToLocalTime():(DateTime?)null;}}
        public void ScheduleLogout(DateTime? localTime){
            DateTime? target=null;
            if(localTime.HasValue){
                DateTime local=localTime.Value.Kind==DateTimeKind.Utc?localTime.Value.ToLocalTime():DateTime.SpecifyKind(localTime.Value,DateTimeKind.Local);
                target=local.ToUniversalTime();
                if(target.Value<=DateTime.UtcNow)throw new ArgumentException("Elige una hora futura para cerrar la sesión.");
                if(target.Value>DateTime.UtcNow.AddDays(1))throw new ArgumentException("El cierre se puede programar como máximo para las próximas 24 horas.");
            }
            lock(scheduleGate)scheduledLogoutUtc=target;
            store.Log(new Status(Light.Gray,target.HasValue?"Cierre de sesión programado":"Cierre programado cancelado",target.HasValue?"AutoNauta cerrará la sesión Nauta y pausará la vigilancia a las "+target.Value.ToLocalTime().ToString("HH:mm")+".":"No se cerrará la sesión automáticamente."));
            var changed=StatusChanged;if(changed!=null)changed(this,EventArgs.Empty);
        }
        void ScheduleTick(object state){if(!closing)RunScheduledLogout(DateTime.UtcNow,15000);}
        internal bool RunScheduledLogout(DateTime utcNow,int retryDelay){
            int generation;
            lock(tokenGate)lock(scheduleGate){
                if(scheduledLogoutRunning||!scheduledLogoutUtc.HasValue||utcNow<scheduledLogoutUtc.Value)return false;
                scheduledLogoutRunning=true;
                scheduledLogoutUtc=null;
                generation=startGeneration;
            }
            try{
                for(int attempt=1;attempt<=3&&!closing;attempt++){
                    try{return TryLogout(generation);}
                    catch(ArgumentException){return false;}
                    catch(Exception){if(attempt<3&&!closing)Thread.Sleep(retryDelay);}
                }
                return false;
            }finally{lock(scheduleGate)scheduledLogoutRunning=false;var changed=StatusChanged;if(changed!=null)changed(this,EventArgs.Empty);}
        }
        // Closes the Nauta session that AutoNauta opened or linked, and pauses the
        // watch first so the automatic login does not open it again.
        public void Logout(){TryLogout(null);}
        bool TryLogout(int? scheduledGeneration,bool requireActive=false){
            lock(tokenGate){
                if(requireActive&&(!running||networkCheckRequested!=0||resumeRequested!=0))return false;
                // A restart supersedes pending retries, even if the user pauses again.
                if(closing||(scheduledGeneration.HasValue&&scheduledGeneration.Value!=startGeneration))return false;
                keepLogoutStatus=true;
                running=false;if(cycle!=null)cycle.Cancel();
            }
            Signal();
            lock(cycleGate){
                loginAwaitingVerification=false;SuspendMonitoring();
                string user,protectedSession,cached;lock(settingsGate){user=Settings.Username;protectedSession=Settings.ProtectedSession;cached=Settings.LastPortalIp;}
                NautaSession session=null;
                if(!String.IsNullOrEmpty(protectedSession)){try{session=new JavaScriptSerializer().Deserialize<NautaSession>(SettingsStore.Unprotect(protectedSession));}catch{session=null;}}
                Set(Light.Gray,"Cerrando sesión Nauta","Vigilancia en pausa. Se pide a Nauta que cierre la sesión.");
                phase="cerrar sesión";
                try{
                    using(var stop=new CancellationTokenSource(25000)){
                        var router=network.Router();var client=network.Client(router,network.PortalAddress(router,cached,stop.Token));
                        // The portal home always shows the login form, even while a session
                        // is open, so only the router's captive probe tells whether time runs.
                        if(session==null||!session.ValidFor(user)){
                            if(network.Captive(router,stop.Token)==CaptiveState.LoginRequired){Closed("No había una sesión Nauta abierta","El router pide acceso a Nauta, así que no se consume tiempo. La vigilancia queda en pausa.");return true;}
                            Set(Light.Red,"No se pudo cerrar la sesión","AutoNauta no tiene los datos de la sesión abierta. Ciérrala desde el equipo o navegador donde se inició. La vigilancia queda en pausa.");
                            throw new ArgumentException("AutoNauta no tiene los datos de la sesión abierta, así que Nauta no le permite cerrarla. Ciérrala desde el equipo o navegador donde se inició.\n\nLa vigilancia quedó en pausa.");
                        }
                        var answer=client.Logout(session,stop.Token);
                        bool confirmed=NautaSession.LogoutConfirmed(answer.Code,answer.Body)||network.Captive(router,stop.Token)==CaptiveState.LoginRequired;
                        if(!confirmed){
                            Set(Light.Red,"Cierre de sesión no confirmado","Nauta no confirmó el cierre. La vigilancia queda en pausa; revisa la sesión en el portal.");
                            throw new ArgumentException("Nauta no confirmó el cierre de la sesión. Revisa el portal desde el navegador.\n\nLa vigilancia quedó en pausa.");
                        }
                        // A deliberate, confirmed logout ends the previous login's cooldown.
                        // Keep all authentication blocks and failed-attempt counters intact.
                        retry.LastLogin=DateTime.MinValue;
                        Closed("Sesión Nauta cerrada","Ya no se consume tiempo. La vigilancia queda en pausa; pulsa Iniciar para volver a conectar.");
                        return true;
                    }
                }
                // ArgumentException was already explained to the user and is never retried.
                catch(ArgumentException){throw;}
                catch(Exception e){Set(Light.Red,"No se pudo cerrar la sesión","No se alcanzó el portal. La vigilancia queda en pausa. "+SafeError(e));throw;}
            }
        }
        void Closed(string message,string detail){
            lock(settingsGate){Settings.ProtectedSession="";store.Save(Settings);}
            lock(metricsGate){metrics.Remaining=null;metrics.AccountNote="Sesión cerrada. El tiempo se consultará al volver a conectar.";}MetricsUpdated();
            accountQueryBlocked=false;nextAccountCheck=DateTime.MinValue;loginSucceededUntil=DateTime.MinValue;
            Set(Light.Gray,message,detail);
        }
        public void SaveSettings(){lock(settingsGate)store.Save(Settings);}
        public void SaveAccount(string user,string password){
            user=(user??"").Trim(); if(user.Length<5||user.Length>254||!user.EndsWith("@nauta.com.cu",StringComparison.OrdinalIgnoreCase)||user.Contains(" "))throw new ArgumentException("Introduce tu cuenta completa de navegación, terminada en @nauta.com.cu.");
            lock(tokenGate){if(cycle!=null)cycle.Cancel();}
            lock(cycleGate){
            bool credentialsChanged=!user.Equals(Settings.Username,StringComparison.OrdinalIgnoreCase)||!String.IsNullOrEmpty(password);
            lock(settingsGate){if(!String.IsNullOrEmpty(password)){if(password.Length>256)throw new ArgumentException("Contraseña demasiado larga.");Settings.ProtectedPassword=SettingsStore.Protect(password);}else if(String.IsNullOrEmpty(Settings.ProtectedPassword))throw new ArgumentException("Introduce la contraseña para guardar la cuenta.");
                if(!user.Equals(Settings.Username,StringComparison.OrdinalIgnoreCase)&&String.IsNullOrEmpty(password))throw new ArgumentException("Al cambiar de usuario debes introducir su contraseña.");
                Settings.Username=user;if(credentialsChanged)Settings.ProtectedSession="";store.Save(Settings);retry.AuthBlocked=false;retry.AuthFailures=0;retry.LastLogin=DateTime.MinValue;}
                if(credentialsChanged){timePolicy.Reset();ResetAccountReading();loginAwaitingVerification=false;loginSucceededUntil=DateTime.MinValue;Count(s=>s.ForgetAuto());}else{accountQueryBlocked=false;nextAccountCheck=DateTime.MinValue;}
            }
            Set(Light.Gray,running?"Cuenta guardada":"Pausado","Cuenta guardada en esta computadora. La contraseña está protegida por Windows.");Signal();
        }
        public void ClearAccount(){Pause();lock(cycleGate){lock(settingsGate){Settings.Username="";Settings.ProtectedPassword="";Settings.ProtectedSession="";store.Save(Settings);retry.AuthBlocked=false;}ResetAccountReading();}Set(Light.Gray,"Pausado","La cuenta guardada se eliminó. No se cerró la sesión Nauta existente.");}
        public void ImportSessionFile(string path){
            ImportSessionHtml(BoundedInput.ReadPage(path));
        }
        internal void ImportSessionHtml(string html){
            lock(tokenGate){if(cycle!=null)cycle.Cancel();}
            lock(cycleGate){
                var session=NautaSession.ReadSavedPage(html,Settings.Username);
                if(session==null)throw new ArgumentException("Selecciona la página HTML de la sesión conectada de Nauta, guardada desde el navegador, con la misma cuenta de AutoNauta.");
                using(var stop=new CancellationTokenSource(15000)){
                    var router=network.Router();var client=network.Client(router,network.PortalAddress(router,Settings.LastPortalIp,stop.Token));
                    var response=client.GetLeftTime(session,stop.Token);var time=response.Code==200?AccountTime.ParseDuration(response.Body):null;
                    if(!time.HasValue)throw new ArgumentException("Nauta no confirmó el contador. Actualiza el tiempo en la página conectada, guárdala e inténtalo de nuevo.");
                    lock(settingsGate){Settings.ProtectedSession=SettingsStore.Protect(new JavaScriptSerializer().Serialize(session));store.Save(Settings);}
                    accountQueryBlocked=false;nextAccountCheck=Settings.ReserveMinutes>0?DateTime.MinValue:SteadyClock.UtcNow.AddSeconds(60);
                    if(running&&Settings.ReserveMinutes==0)ReadTime(time.Value,false);
                    lock(metricsGate){metrics.Remaining=time;metrics.AccountCheckedUtc=DateTime.UtcNow;metrics.AccountNote="Contador vinculado a la sesión del navegador; se consulta cada minuto.";}
                    MetricsUpdated();
                    Count(s=>s.ForgetAuto());
                }
            }
            Signal();
        }
        public void Shutdown(){
            if(Interlocked.Exchange(ref shutdownStarted,1)!=0)return;
            closing=true;lock(tokenGate){running=false;if(cycle!=null)cycle.Cancel();}try{wake.Set();}catch(ObjectDisposedException){}
            if(rateTimer!=null)rateTimer.Dispose();if(logoutTimer!=null)logoutTimer.Dispose();
            lock(ratesGate){rates.TopologyChanged-=NetworkChanged;rates.Dispose();}
            if(worker!=null&&worker.IsAlive)worker.Join(2500);
            history.Finish(network.NowSeconds(),false,false);
            SaveSettings();if(worker==null||!worker.IsAlive)ReleaseWake();
        }
        void Loop(){
            try{
                while(!closing){
                    if(!running){
                        if(!keepLogoutStatus)Set(Light.Gray,"Pausado","No se hacen conexiones. Una sesión Nauta que ya estaba abierta sigue activa.");wake.WaitOne();continue;}
                    if(RunScheduledLogout(DateTime.UtcNow,15000))continue;
                    if(CheckIdle())continue;
                    using(var token=new CancellationTokenSource()){
                        bool networkChanged;
                        lock(tokenGate){cycle=token;networkChanged=Interlocked.Exchange(ref networkCheckRequested,0)!=0;if(!running||closing)token.Cancel();}
                        lock(cycleGate){
                        reserveReached=false;
                        try{
                            token.Token.ThrowIfCancellationRequested();
                            bool resumed=Interlocked.Exchange(ref resumeRequested,0)!=0;
                            if(networkChanged||resumed){
                                BeginRecovery();
                                retry.Failures=0;
                                if(resumed){
                                    nextAccountCheck=DateTime.MinValue;
                                    Set(Light.Yellow,"Windows reanudado","Se comprueban la conexión y el tiempo de Nauta tras la suspensión.");
                                }else Set(Light.Yellow,"Comprobando cambio de red","La red cambió. Se verifica Internet sin esperar el intervalo habitual.");
                            }
                            Cycle(token.Token);
                        }catch(OperationCanceledException){}
                        catch(NetworkFailure e){if(running&&!token.IsCancellationRequested){if(e.Blocked)Set(Light.Red,"Acceso al portal bloqueado","Windows o el software de red rechazó el acceso por el router. "+SafeError(e));else if(e.Certificate){retry.AuthBlocked=true;Set(Light.Red,"Certificado HTTPS no válido","No se enviaron credenciales. Revisa fecha y certificado del portal. "+SafeError(e));}else if(retry.AuthBlocked)Set(Light.Red,"Autenticación detenida","Tres intentos no confirmados. Revisa el portal y guarda de nuevo la cuenta. "+SafeError(e));else if(loginAwaitingVerification){BeginRecovery();Set(Light.Yellow,"Comprobando Internet tras login","Se comprueba si el intento recuperó Internet, sin repetirlo inmediatamente. "+SafeError(e));}else Set(Light.Gray,"Esperando portal","Nauta todavía no responde. Se reintentará automáticamente. "+SafeError(e));}}
                        catch(Exception e){if(running&&!token.IsCancellationRequested){if(loginAwaitingVerification){BeginRecovery();Set(Light.Yellow,"Comprobando Internet tras login","El intento necesita verificación de Internet; se reintentará la comprobación automáticamente. "+SafeError(e));}else Set(Light.Red,"No se pudo continuar",SafeError(e));}}
                        finally{lock(tokenGate){cycle=null;}}
                        // Finish the cycle first so logout does not cancel its own status updates.
                        if(reserveReached&&!token.IsCancellationRequested){
                            try{
                                if(TryLogout(null,true))Notice("Reserva de "+Settings.ReserveMinutes+" min alcanzada. Sesión cerrada y vigilancia en pausa.");
                            }catch(Exception){Notice("Reserva alcanzada. No se confirmó el cierre. Revisa la sesión en Nauta.");}
                        }
                        }
                    }
                    if(!running||closing)continue;
                    int delay=retry.DelaySeconds(Settings.IntervalSeconds)*1000;
                    if(retry.Failures==1||(Current.Light!=Light.Green&&System.Diagnostics.Stopwatch.GetTimestamp()<recoveryUntil))delay=Math.Min(delay,2000);
                    // Poll inactivity during long backoffs without adding network probes.
                    while(Settings.IdleMinutes>0&&delay>15000){
                        if(wake.WaitOne(15000)||CheckIdle()){delay=0;break;}
                        delay-=15000;
                    }
                    if(delay>0)wake.WaitOne(delay);
                }
            }finally{if(closing)ReleaseWake();}
        }
        string SafeError(Exception error){
            return "Fase: "+phase+". Tipo: "+error.GetType().Name+". Código: 0x"+error.HResult.ToString("X8")+". Se omiten mensajes y datos de sesión.";
        }
        // The public probes can take several seconds to fail through a dead VPN.
        // If they have not answered by then, ask the router meanwhile: its redirect
        // to the Nauta portal settles the question without waiting for them. A
        // second working connection (another adapter) normally answers before this.
        internal const int EarlyRouterCheckMs=1500;
        ConnectionCheck CheckInternet(CancellationToken token,out NetworkLink router,out CaptiveState? early){
            router=null;early=null;phase="comprobar Internet";
            var probe=CancellationTokenSource.CreateLinkedTokenSource(token);
            var internet=Task.Run(()=>network.Internet(probe.Token));
            Task<CaptiveState> captive=null;
            try{
                if(Task.WaitAny(new Task[]{internet},EarlyRouterCheckMs,token)<0){
                    phase="comprobar router";
                    try{
                        NetworkLink link=null;
                        captive=Task.Run(()=>{
                            probe.Token.ThrowIfCancellationRequested();
                            link=network.Router();
                            return network.Captive(link,probe.Token);
                        });
                        Task.WaitAny(new Task[]{internet,captive},token);
                        if(internet.Status==TaskStatus.RanToCompletion&&internet.Result.Connected)return internet.Result;
                        Task.WaitAny(new Task[]{captive},token);
                        early=captive.GetAwaiter().GetResult();
                        router=link;
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception){token.ThrowIfCancellationRequested();router=null;early=null;}
                    // Another adapter may have confirmed Internet while the router answered.
                    if(internet.Status==TaskStatus.RanToCompletion&&internet.Result.Connected)return internet.Result;
                    if(early==CaptiveState.LoginRequired)return new ConnectionCheck();
                    phase="comprobar Internet";
                }
                Task.WaitAny(new Task[]{internet},token);
                return internet.GetAwaiter().GetResult();
            }finally{
                probe.Cancel();
                Task pending=captive==null?(Task)internet:Task.WhenAll(internet,captive);
                pending.ContinueWith(done=>{var ignored=done.Exception;probe.Dispose();},CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
            }
        }
        void Cycle(CancellationToken token){
            token.ThrowIfCancellationRequested();
            phase="comprobar enlace";
            if(!network.PhysicalReady()){
                token.ThrowIfCancellationRequested();
                retry.Failures=0;
                Drop(true);
                Set(Light.Yellow,"Sin conexión de red","No hay un enlace Ethernet o Wi-Fi con IPv4 y puerta de enlace disponibles. Se espera al cable, Wi-Fi o configuración de red; no se envía login.");
                return;
            }
            NetworkLink router;CaptiveState? early;
            var connection=CheckInternet(token,out router,out early);
            token.ThrowIfCancellationRequested();
            if(connection.Connected){Connected(connection);Set(Light.Green,"Internet conectado","Conexión comprobada a través de "+connection.Interface.Name+". El programa permanece esperando.");RefreshAccount(token);return;}
            if(SteadyClock.UtcNow<loginSucceededUntil){Set(Light.Yellow,"Nauta conectado; esperando Internet","Nauta confirmó el login. Se verifica la salida actual sin repetir el acceso ni descartar el contador.");return;}
            if(!retry.ConfirmFailure()&&early!=CaptiveState.LoginRequired){
                // A redirect to the Nauta portal from the router itself already
                // confirms the drop; only an inconclusive answer waits for a second probe.
                if(!early.HasValue){
                    phase="comprobar router";
                    try{router=network.Router();early=network.Captive(router,token);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception){token.ThrowIfCancellationRequested();router=null;early=null;}
                }
                if(early!=CaptiveState.LoginRequired){
                    string reason=connection.DnsFailed?"DNS no devolvió direcciones IPv4 para ninguna de las dos pruebas. ":"Primer fallo de conectividad. ";
                    Set(Light.Gray,"Verificando caída",reason+"Se repetirá la comprobación. "+(early.HasValue?network.CaptiveDetail():"Router: no se pudo consultar."));return;
                }
            }
            Drop(false);
            token.ThrowIfCancellationRequested();
            phase="localizar router";
            if(router==null){
                try{router=network.Router();}
                catch(InvalidOperationException){token.ThrowIfCancellationRequested();Set(Light.Yellow,"Router no disponible","Comprueba el cable o Wi-Fi y la puerta de enlace IPv4. Se volverá a buscar el router.");return;}
            }
            string cached;lock(settingsGate)cached=Settings.LastPortalIp;
            CaptiveState access=early??network.Captive(router,token);
            if(!EngineNetwork.InspectPortal(access,()=>network.RouterInternet(router,token))){
                if(connection.DnsFailed)Set(Light.Yellow,"Fallo de DNS en Windows","El router tiene Internet, pero Windows no resolvió las dos pruebas IPv4. Revisa el DNS del adaptador y de la VPN.");
                else Set(Light.Yellow,"Revisar salida de Windows","El router tiene Internet. Las dos pruebas por Windows fallaron. Revisa la VPN, el cortafuegos y el adaptador activo. Se seguirá comprobando sin repetir el login.");
                RefreshAccount(token);return;
            }
            // Missing HTTP redirection does not rule out Nauta. After failed public
            // probes, inspect the authenticated HTTPS portal before deciding to login.
            phase="resolver portal";
            IPAddress address;
            try{address=network.PortalAddress(router,cached,token);}
            catch(IOException){token.ThrowIfCancellationRequested();Set(Light.Yellow,"DNS del portal no disponible","El router no resolvió el portal Nauta y no hay una dirección guardada utilizable. Se reintentará automáticamente.");return;}
            phase="consultar portal";
            lock(settingsGate){if(Settings.LastPortalIp!=address.ToString()){Settings.LastPortalIp=address.ToString();store.Save(Settings);}}
            token.ThrowIfCancellationRequested();
            var client=network.Client(router,address);var response=client.Get(token);
            if(response.Code<200||response.Code>=300){Set(Light.Red,"Error del portal","El portal respondió HTTP "+response.Code+". Se volverá a comprobar sin enviar credenciales.");return;}
            var page=PortalParser.Parse(response.Body,response.Uri);
            if(page.Connected){Set(Light.Yellow,"Sesión abierta sin Internet","Nauta confirma la sesión. Comprueba la línea y la salida de la VPN. La vigilancia continúa sin volver a autenticar.");RefreshAccount(token);return;}
            if(page.SessionInUse){Set(Light.Yellow,"Sesión Nauta en uso","Se espera a que Nauta libere la sesión, sin bloquear permanentemente la cuenta.");return;}
            if(!page.Login){if(page.Fatal)retry.AuthBlocked=true;Set(Light.Red,"Error del portal",page.Error);return;}
            // After the accepted-login grace period, a new login requirement must
            // not credit a later independent recovery to the previous AUTO attempt.
            loginAwaitingVerification=false;Count(s=>s.ForgetAuto());
            // The login form alone does not prove the session ended: Nauta may still
            // answer "en uso". Keep its data so it can still be closed; a new login
            // replaces it and an expired counter query removes it.
            if(!String.IsNullOrEmpty(Settings.ProtectedSession)){lock(metricsGate){metrics.Remaining=null;metrics.AccountNote="Esperando un nuevo contador de Nauta.";}MetricsUpdated();}
            if(!Settings.AutoLoginEnabled){Set(Light.Yellow,"Login automático desactivado","Nauta solicita acceso. La vigilancia continúa sin iniciar sesión automáticamente.");return;}
            if(retry.AuthBlocked){Set(Light.Red,"Autenticación detenida","Revisa el portal y guarda nuevamente la cuenta para permitir otro intento.");return;}
            if(SteadyClock.UtcNow<loginSucceededUntil){Set(Light.Yellow,"Esperando recuperación","Se envió un inicio de sesión recientemente. Esperando la conexión antes de repetirlo.");return;}
            string user,protectedPassword;lock(settingsGate){user=Settings.Username;protectedPassword=Settings.ProtectedPassword;}
            if(String.IsNullOrEmpty(user)||String.IsNullOrEmpty(protectedPassword)){Set(Light.Red,"Falta configurar la cuenta","El portal está disponible. Introduce usuario y contraseña en la ventana y pulsa Guardar cuenta.");return;}
            if(!retry.CanLogin(SteadyClock.UtcNow)){Set(Light.Yellow,"Esperando próximo intento","El portal está disponible. Se espacian los intentos para evitar repetir autenticaciones.");return;}
            Set(Light.Yellow,"Iniciando sesión","El portal de Nauta está disponible. Intentando recuperar la sesión por el router.");
            string password=SettingsStore.Unprotect(protectedPassword);token.ThrowIfCancellationRequested();retry.LastLogin=SteadyClock.UtcNow;
            phase="iniciar sesión";loginAwaitingVerification=true;BeginRecovery();
            PageResponse logged;try{logged=retry.LoginAttempt(delegate{Count(s=>s.Attempt());return client.Login(page,user,password,token);});}finally{password=null;}
            token.ThrowIfCancellationRequested();
            if(logged.Code<200||logged.Code>=300){loginAwaitingVerification=false;Count(s=>s.ForgetAuto());bool blocked=retry.AuthenticationFailed();Set(Light.Red,"Error al iniciar sesión","Nauta devolvió HTTP "+logged.Code+(blocked?". Se alcanzaron tres fallos; guarda nuevamente la cuenta después de revisar el portal.":". Esperando antes de repetir el intento."));return;}
            phase="interpretar respuesta del login";
            var answer=PortalParser.Parse(logged.Body,logged.Uri);
            if(answer.Fatal)retry.AuthBlocked=true;
            if(answer.SessionInUse){loginAwaitingVerification=false;Count(s=>s.ForgetAuto());Set(Light.Yellow,"Sesión Nauta en uso","Se espera a que Nauta libere la sesión antes del próximo intento.");return;}
            if(answer.Error.Length>0&&!answer.Login&&!answer.Connected){loginAwaitingVerification=false;Count(s=>s.ForgetAuto());retry.AuthenticationFailed();Set(Light.Red,"Nauta devolvió un error",answer.Error+(retry.AuthBlocked?" Los intentos quedaron detenidos hasta revisar y guardar de nuevo la cuenta.":""));return;}
            if(answer.Connected){Count(s=>s.Accepted());loginSucceededUntil=SteadyClock.UtcNow.AddMinutes(3);retry.Failures=0;}
            phase="guardar contador del login";
            try{
                var captured=network.CaptureSession(page,logged,user);
                if(captured!=null){lock(settingsGate){Settings.ProtectedSession=SettingsStore.Protect(new JavaScriptSerializer().Serialize(captured));store.Save(Settings);}accountQueryBlocked=false;nextAccountCheck=DateTime.MinValue;}
                else if(answer.Connected){lock(settingsGate){Settings.ProtectedSession="";store.Save(Settings);}}
            }catch(OperationCanceledException){throw;}
            catch(Exception e){token.ThrowIfCancellationRequested();lock(metricsGate)metrics.AccountNote="No se pudo guardar el contador. "+SafeError(e);MetricsUpdated();Set(Light.Yellow,"Contador pendiente","El contador no impide verificar Internet. "+SafeError(e));}
            phase="verificar Internet tras login";var restored=network.Internet(token);token.ThrowIfCancellationRequested();
            if(restored.Connected){Connected(restored);Set(Light.Green,"Internet recuperado","Acceso a Internet comprobado después de iniciar sesión en Nauta.");RefreshAccount(token);return;}
            if(answer.Connected){Set(Light.Yellow,"Nauta conectado; esperando Internet","La sesión está abierta. El verde aparecerá cuando se confirme el acceso a Internet.");}
            else {loginAwaitingVerification=false;Count(s=>s.ForgetAuto());retry.AuthenticationFailed();Set(Light.Red,"Inicio de sesión no confirmado",retry.AuthBlocked?"Tres intentos no confirmados. Revisa el portal y guarda nuevamente la cuenta antes de continuar.":"El portal devolvió el formulario de acceso. No se confirmó la reconexión; se esperará antes de reintentar.");}
        }
        void RefreshAccount(CancellationToken token){
            phase="consultar contador";
            if(Interlocked.Exchange(ref accountCheckRequested,0)!=0)nextAccountCheck=DateTime.MinValue;
            if(SteadyClock.UtcNow<nextAccountCheck||accountQueryBlocked)return;nextAccountCheck=SteadyClock.UtcNow.AddSeconds(60);
            string user,encrypted,protectedSession;lock(settingsGate){user=Settings.Username;encrypted=Settings.ProtectedPassword;protectedSession=Settings.ProtectedSession;}
            if(String.IsNullOrEmpty(user)||String.IsNullOrEmpty(encrypted)){lock(metricsGate){metrics.AccountNote="Guarda tu cuenta para consultar el tiempo.";}MetricsUpdated();return;}
            try{
                var router=network.Router();var client=network.Client(router,network.PortalAddress(router,Settings.LastPortalIp,token));
                if(!String.IsNullOrEmpty(protectedSession)){
                    NautaSession session=null;try{session=new JavaScriptSerializer().Deserialize<NautaSession>(SettingsStore.Unprotect(protectedSession));}catch{}
                    if(session!=null&&session.ValidFor(user)){
                        var left=client.GetLeftTime(session,token);var duration=left.Code==200?AccountTime.ParseDuration(left.Body):null;
                        if(duration.HasValue){
                            token.ThrowIfCancellationRequested();
                            lock(metricsGate){metrics.Remaining=duration;metrics.AccountCheckedUtc=DateTime.UtcNow;metrics.AccountNote="Tiempo confirmado por Nauta; se actualiza cada minuto.";}
                            ReadTime(duration.Value,true);MetricsUpdated();return;
                        }
                        if(!AccountTime.SessionExpired(left.Code,left.Body))throw new IOException("No se pudo actualizar el contador de la sesión.");
                    }
                    lock(settingsGate){Settings.ProtectedSession="";store.Save(Settings);}lock(metricsGate)metrics.Remaining=null;
                }
                var home=client.Get(token);var form=PortalParser.Parse(home.Body,home.Uri);if(!form.Login)throw new InvalidOperationException("Nauta no ofreció el formulario de información de cuenta.");
                string password=SettingsStore.Unprotect(encrypted);PageResponse info;try{info=client.QueryAccount(form,user,password,token);}finally{password=null;}
                token.ThrowIfCancellationRequested();
                if(info.Code==401||info.Code==403){
                    accountQueryBlocked=true;nextAccountCheck=DateTime.MaxValue;
                    lock(metricsGate){metrics.AccountNote="Nauta rechazó la consulta de cuenta (HTTP "+info.Code+"). Las consultas con contraseña quedan detenidas; revisa y guarda la cuenta o vincula una sesión válida.";}
                    MetricsUpdated();return;
                }
                if(info.Code!=200)throw new InvalidOperationException("La consulta de cuenta no respondió correctamente.");
                var reading=AccountTime.Parse(info.Body);accountQueryBlocked=reading.CredentialsRejected;
                if(reading.Remaining.HasValue)ReadTime(reading.Remaining.Value,false);
                if(!reading.Remaining.HasValue)nextAccountCheck=DateTime.MaxValue;
                lock(metricsGate){metrics.Remaining=reading.Remaining;metrics.Credit=reading.Credit;metrics.AccountCheckedUtc=DateTime.UtcNow;metrics.AccountNote=reading.Note;}MetricsUpdated();
            }catch(OperationCanceledException){throw;}
            catch{token.ThrowIfCancellationRequested();lock(metricsGate){metrics.AccountNote="No se pudo actualizar el tiempo. Se conserva la última consulta, si existe.";}MetricsUpdated();}
        }
    }
}
