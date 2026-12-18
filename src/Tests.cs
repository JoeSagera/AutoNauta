using System;
using System.Net;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Threading;
using System.Reflection;
namespace NautaReconnect {
    public static class CoreTests {
        static int passed,failed;
        static void Check(string name, Action test) { try { test(); passed++; Console.WriteLine("PASS " + name); } catch(Exception e) { failed++;Console.WriteLine("FAIL " + name + ": " +e.GetBaseException().GetType().Name+" 0x"+e.GetBaseException().HResult.ToString("X8")+" "+ e.GetBaseException().Message); } }
        static void Assert(bool value, string message) { if(!value) throw new Exception(message); }
        static readonly Uri Origin = new Uri("https://secure.etecsa.net:8443/nauta/login.jsp");
        sealed class SharingFailure:IOException{internal SharingFailure(int code=32):base("fake-sensitive-session-data"){HResult=unchecked((int)0x80070000)|code;}}
        static string LoginHtml(string target) {
            return "<html><form id='formulario' method='post' action='"+target+"'><input type=hidden name=CSRFHW value='a&amp;b'><input name=wlanuserip type=hidden value='192.0.2.1'><input type=text name=username><input type=password name=password><input type=submit name=submit value=Aceptar></form></html>";
        }
        static string OnlineHtml(){
            return "<div>Usted está conectado</div><input value='Cerrar sesión'>"+
                "<script>function updateAvailableTime(){var urlParam=\"op=getLeftTime&ATTRIBUTE_UUID=12345678abcdef&CSRFHW=online-csrf\""+
                "+\"&wlanuserip=192.0.2.20\"+\"&ssid=nauta_hogar\"+\"&loggerId=logger+test%40nauta.com.cu\""+
                "+\"&domain=\"+\"&username=test@nauta.com.cu\"+\"&wlanacname=\"+\"&wlanmac=\";}</script>";
        }
        static string SavedOnline(){return "<!-- saved from url=(0085)https://secure.etecsa.net:8443/web/online.do?CSRFHW=online-csrf& -->"+OnlineHtml();}
        sealed class FakePortal:IPortalClient{
            internal int Logins,Queries,TimeQueries;
            internal string LoginAnswer=OnlineHtml(),TimeAnswer="125:09:30";
            internal int QueryCode=200;
            internal NautaSession LastSession;
            internal Func<PortalPage,string,string,CancellationToken,PageResponse> OnLogin;
            internal int Logouts,LogoutCode=200;
            internal string LogoutAnswer="logoutcallback('SUCCESS');",HomeBody=LoginHtml("/LoginServlet");
            internal NautaSession LoggedOut;
            public PageResponse Get(CancellationToken token){return new PageResponse{Code=200,Uri=Origin,Body=HomeBody};}
            public PageResponse Logout(NautaSession session,CancellationToken token){Logouts++;LoggedOut=session;return new PageResponse{Code=LogoutCode,Uri=new Uri(Origin,"/LogoutServlet"),Body=LogoutAnswer};}
            public PageResponse Login(PortalPage form,string user,string password,CancellationToken token){Logins++;if(OnLogin!=null)return OnLogin(form,user,password,token);return new PageResponse{Code=200,Uri=new Uri(Origin,"/web/online.do?CSRFHW=online-csrf"),Body=LoginAnswer};}
            public PageResponse QueryAccount(PortalPage form,string user,string password,CancellationToken token){Queries++;return new PageResponse{Code=QueryCode,Uri=new Uri(Origin,"/EtecsaQueryServlet"),Body="<tr><td>Crédito</td><td>250.00 CUP</td></tr>"};}
            public PageResponse GetLeftTime(NautaSession session,CancellationToken token){TimeQueries++;LastSession=session;return new PageResponse{Code=200,Body=TimeAnswer,Uri=new Uri(Origin,"/EtecsaQueryServlet")};}
        }
        sealed class Scenario:IDisposable{
            internal readonly string DirectoryPath=Path.Combine(Path.GetTempPath(),"AutoNautaReconnect-"+Guid.NewGuid().ToString("N"));
            internal readonly FakePortal Portal=new FakePortal();
            internal readonly Engine Engine;
            internal bool Internet,RouterInternet,PhysicalReady=true,DnsFailed;
            internal CaptiveState Captive=CaptiveState.Unknown;
            internal Func<CancellationToken,CaptiveState> OnCaptive;
            internal int DirectChecks,InternetChecks,InternetDelayMs;
            internal Scenario(){
                var link=new NetworkLink{Name="Router de prueba",Index=10,LocalIp=IPAddress.Parse("192.0.2.20")};
                var store=new SettingsStore(DirectoryPath);store.Save(new AppSettings{Username="test@nauta.com.cu",ProtectedPassword=SettingsStore.Protect("fake-password")});
                Engine=new Engine(store,true,new EngineNetwork{
                    PhysicalReady=()=>PhysicalReady,
                    Internet=token=>{Interlocked.Increment(ref InternetChecks);if(InternetDelayMs>0)token.WaitHandle.WaitOne(InternetDelayMs);token.ThrowIfCancellationRequested();return new ConnectionCheck{Connected=Internet,Interface=link,DnsFailed=DnsFailed};},Router=()=>link,Captive=(router,token)=>OnCaptive==null?Captive:OnCaptive(token),
                    RouterInternet=(router,token)=>{DirectChecks++;return RouterInternet;},PortalAddress=(router,cached,token)=>IPAddress.Parse("192.0.2.30"),Client=(router,address)=>Portal});
                Engine.Start();
            }
            internal void Cycle(){typeof(Engine).GetMethod("Cycle",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(Engine,new object[]{CancellationToken.None});}
            public void Dispose(){Engine.Shutdown();foreach(string file in Directory.GetFiles(DirectoryPath))File.Delete(file);Directory.Delete(DirectoryPath);}
        }
        sealed class WorkerScenario:IDisposable{
            readonly string path=Path.Combine(Path.GetTempPath(),"AutoNautaNetworkEvents-"+Guid.NewGuid().ToString("N"));
            internal readonly Engine Engine;
            internal readonly FakePortal Portal=new FakePortal();
            internal volatile bool Physical=true,Connected=true;
            internal int InternetChecks;
            internal Func<CancellationToken,bool> OnInternet;
            internal WorkerScenario(bool allowPortal=false,Func<double> clock=null,Func<double?> idle=null){
                var link=new NetworkLink{Name="Red de prueba",Index=10,LocalIp=IPAddress.Parse("192.0.2.20")};
                var store=new SettingsStore(path);if(allowPortal)store.Save(new AppSettings{Username="test@nauta.com.cu",ProtectedPassword=SettingsStore.Protect("fake-password")});
                Engine=new Engine(store,false,new EngineNetwork{
                    NowSeconds=clock??RateMonitor.NowSeconds,IdleSeconds=idle??IdlePolicy.WindowsIdleSeconds,
                    PhysicalReady=()=>Physical,
                    Internet=token=>{Interlocked.Increment(ref InternetChecks);bool online=OnInternet==null?Connected:OnInternet(token);return new ConnectionCheck{Connected=online,Interface=link,LatencyMs=83,LatencyHost="www.gstatic.com"};},
                    Router=()=>{if(allowPortal)return link;throw new Exception("No debe consultar el portal en esta prueba");},
                    Captive=(router,token)=>CaptiveState.LoginRequired,PortalAddress=(router,cached,token)=>IPAddress.Parse("192.0.2.30"),Client=(router,address)=>Portal
                });
            }
            internal void WaitFor(Func<bool> condition,int milliseconds=2000){
                var watch=System.Diagnostics.Stopwatch.StartNew();while(!condition()&&watch.ElapsedMilliseconds<milliseconds)Thread.Sleep(10);
                Assert(condition(),"No respondió a tiempo a la condición de red");
            }
            internal void WaitIdle(){WaitFor(()=>typeof(Engine).GetField("cycle",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(Engine)==null);}
            public void Dispose(){Engine.Shutdown();foreach(string file in Directory.GetFiles(path))File.Delete(file);Directory.Delete(path);}
        }
        public static int Run() {
            Check("Seguridad · el auxiliar limita los campos antes de reservar memoria",delegate{
                using(var buffer=new MemoryStream()){
                    var writer=new BinaryWriter(buffer);
                    writer.Write(new string('ñ',200));writer.Write(new string('x',33));writer.Flush();buffer.Position=0;
                    var reader=new BinaryReader(buffer);
                    Assert(NetworkWorker.ReadField(reader,400)==new string('ñ',200),"UTF-8 incorrecto");
                    try{NetworkWorker.ReadField(reader,32);throw new Exception("Campo demasiado grande");}catch(InvalidDataException){}
                }
            });
            Check("Seguridad · rechaza rutas ambiguas y excluye nombres de túnel de la IA",delegate{
                foreach(var path in new[]{@"\\example.invalid\a.exe",@"C:\a.\b.exe",@"C:\a\..\b.exe",@"C:\*.exe",@"C:\x.exe:stream.exe","svc:WireGuardTunnel$PruebaPrivada"})
                    Assert(!NetworkFilters.Safe(path),"Destino ambiguo");
                Assert(!NetworkFilters.LocalFile(@"\\example.invalid\archivo.conf"),"Red permitida");
                var advice=new TrafficAdvice(0,TimeSpan.Zero,false,false);
                advice.Add("svc:WireGuardTunnel$PruebaPrivada",false,false,null,null,null,1,false,false);
                Assert(!advice.ToString().Contains("PruebaPrivada"),"Identificador VPN");
                try{VpnVault.Verify("otro.exe");throw new Exception("Binario no verificado");}catch(InvalidDataException){}
            });
            Check("Seguridad · ZIP local sin extracción, rechaza rutas y duplicados",delegate{
                string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
                string key=Convert.ToBase64String(new byte[32]);
                string cfg="[Interface]\nPrivateKey="+key+"\n[Peer]\nPublicKey="+key+"\nAllowedIPs=::/0";
                try{
                    foreach(string name in new[]{"Test.conf","../Otro.conf","TEST.conf"}){
                        using(var file=File.Create(path))
                        using(var zip=new System.IO.Compression.ZipArchive(file,System.IO.Compression.ZipArchiveMode.Create)){
                            using(var output=new StreamWriter(zip.CreateEntry(name).Open()))output.Write(cfg);
                            if(name=="TEST.conf")using(var output=new StreamWriter(zip.CreateEntry("test.conf").Open()))output.Write(cfg);
                        }
                        byte[] retained=null;
                        try{VpnVault.ReadExport(path,(n,b)=>retained=b);Assert(name=="Test.conf","Entrada inválida aceptada");}
                        catch(InvalidDataException){Assert(name!="Test.conf","ZIP válido rechazado");}
                        if(retained!=null)Assert(Array.TrueForAll(retained,b=>b==0),"Búfer sin limpiar");
                    }
                }finally{File.Delete(path);}
            });
            Check("VPN · nombres, intercambio y exclusión de túneles activos",delegate{
                Assert(!WireGuardVpn.Valid("..") && !WireGuardVpn.Valid("LPT1") && !WireGuardVpn.Valid("a/b") && WireGuardVpn.Valid("Casa_1"),"Nombre de túnel");
                Assert(WireGuardVpn.Latest("A\t123\nB\t234\n")==234,"Último intercambio");
                var items=new[]{new TunnelInfo{Name="A",Managed=true,Running=true},new TunnelInfo{Name="B",Managed=true}};
                try{WireGuardVpn.ValidateChange(items,"B",true);throw new Exception("Permitió solapamiento");}catch(InvalidOperationException){}
                WireGuardVpn.ValidateChange(items,"A",false);
            });
            Check("VPN · descarta scripts y valida la copia cifrada con datos sintéticos",delegate{
                string k=Convert.ToBase64String(new byte[32]);
                string cfg="[Interface]\nPrivateKey="+k+"\n[Peer]\nAllowedIPs=0.0.0.0/0\nPublicKey="+k;
                byte[] data=Encoding.UTF8.GetBytes(cfg);
                VpnVault.Validate("Test",data);
                try{VpnVault.Validate("Test",Encoding.UTF8.GetBytes(cfg+"\nPostUp=ignored"));throw new Exception("Aceptó directiva");}catch(InvalidDataException){}
                var encrypted=VpnVault.Protect(data,"Test");
                Assert(Encoding.UTF8.GetString(System.Security.Cryptography.ProtectedData.Unprotect(encrypted,null,System.Security.Cryptography.DataProtectionScope.LocalMachine))==cfg,"DPAPI");
            });
            Check("simplewall · migración aislada, paquetes y compatibilidad con tres perfiles",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Legacy-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    string sid="S-1-15-2-1-2-3-4-5-6-7",file=Path.Combine(dir,"profile.xml");
                    File.WriteAllText(file,"<root><apps><item path='Dhcp'/><item path='"+sid+"'/></apps></root>");
                    File.WriteAllText(Path.Combine(dir,"qos.json"),"[[],[],[]]");
                    File.WriteAllText(Path.Combine(dir,"red.json"),"[[],[],[]]");
                    var profiles=new TrafficProfiles(dir);profiles.Import(SimplewallImport.Read(file));
                    profiles.Toggle(0,@"C:\Demo.exe");
                    Assert(new TrafficProfiles(dir)[3].Contains("pkg:"+sid) && profiles.Legacy.Skipped.Length==1 && new QosProfiles(dir)[3].Count==0,"Perfil");
                    profiles.Toggle(3,"pkg:"+sid);
                    Assert(new TrafficProfiles(dir)[0].Count==1 && new TrafficProfiles(dir)[3].Count==0,"Independencia");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Respuesta IA · selección parcial, QoS y bloqueos independientes por perfil",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaIA-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    var profiles=new TrafficProfiles(dir);var qos=new QosProfiles(dir);
                    string game=@"C:\Games\Juego.exe",sync=@"C:\Apps\Sync.exe",extra=@"C:\Apps\Extra.exe";
                    profiles.Toggle(0,game);profiles.Toggle(2,sync);
                    qos.Save(0,new QosRule{Path=sync,Kbps=600,Dscp=-1});
                    var import=new AdviceImport(0,profiles,qos,new[]{game,sync,extra},NetworkFilters.Safe);
                    import.Parse("Texto explicativo\nAUTONAUTA | Gaming\nJuego.exe | permitir | alta | 0\nSync.exe | permitir | baja | mantener\nExtra.exe | bloquear | mantener | mantener\nFIN AUTONAUTA\nBloquear Juego.exe");
                    Assert(import.Changes.Count==3 && profiles[0].Contains(game),"Revisión prematura");
                    import.Save(import.Changes.GetRange(0,2));
                    profiles=new TrafficProfiles(dir);qos=new QosProfiles(dir);
                    Assert(profiles[0].Count==0 && profiles[2].Contains(sync) && qos[0][game].Dscp==46 && qos[0][sync].Kbps==600 && qos[0][sync].Dscp==8,"Selección incorrecta");
                    import=new AdviceImport(0,profiles,qos,new[]{game,sync,extra},NetworkFilters.Safe);
                    import.Parse("Bloquear: Extra.exe\n| Sync.exe | permitir | normal | 0 |");
                    import.Save(import.Changes);
                    Assert(profiles[0].Contains(extra) && !qos[0].ContainsKey(sync),"No aplicó tabla o acción directa");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Respuesta IA · ignora rutas externas, conflictos, servicios protegidos y otro perfil",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaIA-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    var import=new AdviceImport(0,new TrafficProfiles(dir),new QosProfiles(dir),
                        new[]{@"C:\Uno\App.exe",@"C:\Dos\App.exe",@"C:\Sync.exe",@"C:\Otra.exe","svc:Dhcp","svc:BITS"},NetworkFilters.Safe);
                    import.Parse("AUTONAUTA | Productividad\nSync.exe | bloquear\nFIN AUTONAUTA");
                    Assert(import.Changes.Count==0 && import.Issues.Count==1,"Perfil ajeno");
                    import.Parse("AUTONAUTA | Gaming\nSync.exe | bloquear");
                    Assert(import.Changes.Count==0,"Bloque truncado");
                    import.Parse("App.exe | bloquear\nSync.exe | bloquear\nSync.exe | permitir\nOtra.exe | permitir | alta | -3\nServicio Dhcp | bloquear\nServicio BITS | permitir | alta | 0\nC:\\X.exe | bloquear\npowershell.exe -Command algo");
                    Assert(import.Changes.Count==0 && import.Issues.Count>=6,"Importó valores inválidos");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Velocidad · muestras HTTPS, unidades y redes móviles",delegate{
                Assert(SpeedMeasurement.Rate(128000,1000)==1024,"Conversión de kb/s");
                Assert(SpeedMeasurement.Variation(new double[]{100,120,110,100,100})==10,"Variación");
                Assert(ConnectionKind.Mobile(8)=="3G" && ConnectionKind.Mobile(32)=="4G / LTE" && ConnectionKind.Mobile(128)=="5G" && ConnectionKind.Mobile(0)=="Móvil","Tipo móvil");
            });
            Check("Velocidad · historial persistente, plan personalizado y contexto opcional",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaSpeed-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    Assert(!ProviderSpeed.Load(dir).Known,"Presupone un plan");
                    ProviderSpeed.Plans[6].Save(dir);
                    var plan=ProviderSpeed.Load(dir);
                    Assert(plan.Down==4096 && plan.Up==1024 && plan.Index==6,"Plan de ETECSA");
                    plan.Up=800;plan.Save(dir);
                    Assert(ProviderSpeed.Load(dir).Index==1,"Velocidad personalizada");
                    var log=new SpeedLog(dir);
                    for(int i=1;i<=101;i++)log.Add(new SpeedRecord{Date="2026-12-17 18:00:00",Link="Wi-Fi",Down=i,Up=610,Latency=145,Jitter=27,Short=true});
                    log=new SpeedLog(dir);
                    Assert(log.Items.Count==100 && log.Items[0].Down==101 && log.Items[99].Down==2,"Retención del registro");
                    var prompt=new TrafficAdvice(0,TimeSpan.Zero,false,false,null,log.Items.GetRange(0,1),null,"Juego de prueba",false).ToString();
                    Assert(prompt.Contains("101 kb/s") && !prompt.Contains("100 kb/s") && !prompt.Contains("4096") && prompt.Contains("Juego de prueba") && !prompt.Contains("Nº |"),"Contexto incorrecto");
                    var withoutUsage=new TrafficAdvice(0,TimeSpan.Zero,false,false,plan);
                    withoutUsage.Add("test.exe",true,false,null,new Traffic{Up=7654321},null,1,true,false);
                    Assert(!withoutUsage.ToString().Contains("7654321") && !withoutUsage.ToString().Contains("Wi-Fi") && withoutUsage.ToString().Contains("800 kb/s"),"Compartió algo no solicitado");
                    log.Clear();Assert(new SpeedLog(dir).Items.Count==0,"Borrado de historial");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Control de red · selección masiva aislada y sin escrituras parciales",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaGrupo-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    var profiles=new TrafficProfiles(dir);
                    string[] visible={@"C:\Apps\A.exe",@"C:\Apps\B.exe"};
                    profiles.Toggle(0,@"C:\Otras\C.exe");
                    profiles.SetAllowed(0,visible,false);
                    Assert(new TrafficProfiles(dir)[0].Count==3 && profiles[1].Count==0,"No guardó la selección");
                    profiles.SetAllowed(0,visible,true);
                    Assert(new TrafficProfiles(dir)[0].SetEquals(new[]{@"C:\Otras\C.exe"}),"Modificó lo oculto");
                    try{profiles.SetAllowed(0,new[]{visible[0],"svc:Dhcp"},false);throw new Exception("Servicio protegido");}
                    catch(InvalidOperationException){}
                    Assert(profiles[0].Count==1 && new TrafficProfiles(dir)[0].Count==1,"Cambio parcial");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Control de red · muestra carpeta y nombre descriptivo de servicio",delegate{
                var app=new TrafficIdentity(@"C:\Ejemplo\CarpetaPrueba\appX.exe",null);
                Assert(app.Column=="CarpetaPrueba" && app.Search.Contains("appX.exe"),"Identidad incompleta");
                Assert(new TrafficIdentity("svc:Nombre","Descripción legible").Column=="Descripción legible","Servicio");
            });
            Check("Consultar IA · perfil seleccionado, tráfico y reglas sin rutas privadas",delegate{
                var advice=new TrafficAdvice(1,TimeSpan.FromSeconds(60),true,false);
                advice.Add(@"C:\Users\Privado\Juego.exe",true,false,new QosRule{Dscp=46},new Traffic{Down=100,Up=50},new Traffic{Down=200,Up=50},2,true,false);
                advice.Add(@"C:\Users\Privado\Sync.exe",true,true,null,null,null,1,true,false);
                advice.Add("svc:Ejemplo",false,false,null,null,null,1,true,true);
                string output=advice.ToString();
                Assert(output.Contains("Productividad") && !output.Contains("Privado") && output.Contains("Juego.exe | Permitido | Alta | 50 | 25 | 250"),"Datos incorrectos");
                Assert(output.Contains("Sync.exe | Bloqueado") && output.Contains("Protegido") && output.Contains("Compartido"),"Faltan estados");
            });
            Check("QoS · prioridad y límite por perfil, bloqueo reversible y restablecimiento",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaQoS-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    string game=@"C:\Games\José's Game.exe",sync=@"C:\Apps\Sync.exe";
                    var qos=new QosProfiles(dir);
                    var blocks=new TrafficProfiles(dir);
                    qos.Save(0,new QosRule{Path=game,Dscp=46});
                    qos.Save(0,new QosRule{Path=sync,Dscp=8,Kbps=512});
                    qos.Save(1,new QosRule{Path=sync,Dscp=-1,Kbps=1024});
                    qos=new QosProfiles(dir);
                    Assert(qos[0][game].Dscp==46 && qos[0][game].Kbps==0 && qos[0][sync].Kbps==512,"Reglas de Gaming");
                    Assert(qos[1][sync].Kbps==1024 && qos[2].Count==0 && blocks[0].Count==0,"Perfiles mezclados");
                    blocks.Toggle(0,sync);
                    Assert(qos.Effective(0,blocks[0]).Count==1,"Un bloqueo debe prevalecer");
                    blocks.Toggle(0,sync);
                    Assert(qos.Effective(0,blocks[0]).Count==2,"No recuperó la prioridad");
                    qos.Save(0,new QosRule{Path=sync,Dscp=-1});
                    Assert(!new QosProfiles(dir)[0].ContainsKey(sync),"No retiró el límite");
                }finally{Directory.Delete(dir,true);}
            });
            Check("QoS · rechaza ámbitos globales, servicios y valores no permitidos",delegate{
                foreach(var rule in new[]{new QosRule{Path=@"C:\*.exe",Dscp=46},new QosRule{Path="svc:BITS",Dscp=8},
                    new QosRule{Path=@"C:\Game.exe",Dscp=77},new QosRule{Path=@"C:\Game.exe",Dscp=-1,Kbps=-20}}){
                    try{rule.Validate();throw new Exception("Aceptó una política incorrecta");}catch(InvalidDataException){}
                }
            });
            Check("Control de red · perfiles independientes y persistentes",delegate{
                string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"AutoNautaRed-"+Guid.NewGuid().ToString("N"))).FullName;
                try{
                    var profiles=new TrafficProfiles(dir);
                    profiles.Toggle(0,@"C:\Games\Updater.exe");profiles.Toggle(2,"svc:BITS");
                    profiles=new TrafficProfiles(dir);
                    Assert(profiles[0].SetEquals(new[]{@"c:\games\updater.exe"}) && profiles[1].Count==0 && profiles[2].SetEquals(new[]{"svc:BITS"}),"Perfiles mezclados");
                    profiles.Toggle(0,@"c:\games\updater.exe");
                    Assert(new TrafficProfiles(dir)[0].Count==0,"No retiró el bloqueo");
                }finally{Directory.Delete(dir,true);}
            });
            Check("Control de red · WFP x64 y destinos protegidos",delegate{
                Assert(NetworkFilters.LayoutValid(),"Estructuras WFP incorrectas");
                foreach(string key in new[]{"svc:dNsCaChe","svc:DHCP","svc:",@"C:\Windows\System32\svchost.exe",@"C:\AutoNauta.exe",@"\\host\app.exe","PID 4"})
                    Assert(!NetworkFilters.Safe(key),"Destino no protegido "+key);
            });
            Check("Control de red · separa PID y dirección IPv4 e IPv6 sin duplicar retransmisiones",delegate{
                using(var trace=new TrafficTrace()){
                    trace.Count(10,10,10);trace.Count(26,10,20);trace.Count(11,10,40);trace.Count(27,10,80);
                    trace.Count(14,10,99);trace.Count(11,20,7);
                    var chunk=trace.Read();
                    Assert(chunk[10].Up==30 && chunk[10].Down==120 && chunk[20].Down==7 && trace.Read().Count==0,"Tráfico incorrecto");
                }
            });
            Check("Rechazos 401 y 403 informativos no repiten credenciales ni bloquean login",delegate{
                foreach(int code in new[]{401,403})using(var test=new Scenario()){
                    test.Internet=true;test.Portal.QueryCode=code;
                    for(int i=0;i<5;i++){test.Engine.CheckNow();test.Cycle();}
                    var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test.Engine);
                    Assert(test.Portal.Queries==1&&!retry.AuthBlocked&&test.Engine.Current.Light==Light.Green&&test.Engine.Metrics.AccountNote.Contains(code.ToString()),"Repite consulta rechazada o altera vigilancia/login");
                    test.Engine.SaveAccount("test@nauta.com.cu","");test.Engine.CheckNow();test.Cycle();Assert(test.Portal.Queries==2,"Guardar cuenta no permite revisar la consulta de nuevo");
                    test.Engine.ImportSessionHtml(SavedOnline());test.Engine.CheckNow();test.Cycle();
                    Assert(test.Portal.Queries==2&&test.Portal.TimeQueries==2&&test.Engine.Metrics.Remaining.HasValue,"Una sesión válida vuelve a consultar contador sin contraseña");
                }
            });
            Check("AUTO aceptado que pierde la sesión no cuenta como efectivo por recuperación independiente",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();Assert(test.Portal.Logins==1&&test.Engine.Metrics.AutoLoginSuccesses==0,"Precondición de login aceptado aún sin Internet");
                    typeof(Engine).GetField("loginSucceededUntil",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(test.Engine,DateTime.UtcNow.AddSeconds(-1));
                    test.Engine.SetAutoLogin(false);test.Cycle();test.Cycle();
                    Assert(!String.IsNullOrEmpty(test.Engine.Settings.ProtectedSession)&&test.Engine.Current.Message=="Login automático desactivado","Precondición de MAN; se conservan los datos para poder cerrar la sesión");
                    test.Internet=true;test.Cycle();Assert(test.Engine.Metrics.AutoLoginSuccesses==0&&test.Portal.Logins==1,"Atribuye a AUTO una recuperación independiente tras perder la sesión");
                }
            });
            Check("Presupuesto de documento limita muchas operaciones HTML cortas y se reinicia",delegate{
                var html=new StringBuilder("<form method=post action=/LoginServlet>");string tag="<input "+new string('a',1000)+">";
                for(int i=0;i<900;i++)html.Append(tag);html.Append("</form>");string body=html.ToString();
                var watch=System.Diagnostics.Stopwatch.StartNew();var parsed=PortalParser.Parse(body,Origin);
                Assert(parsed.Fatal&&!parsed.Login&&parsed.Error.Contains("límite")&&watch.ElapsedMilliseconds<3500,"Muchas operaciones pequeñas superan el presupuesto total");
                watch.Restart();Assert(NautaSession.ReadSavedPage("<!-- saved from url=(0060)https://secure.etecsa.net:8443/web/online.do -->"+body,"test@nauta.com.cu")==null&&watch.ElapsedMilliseconds<3500,"La importación no conserva el mismo presupuesto en llamadas anidadas");
                Assert(PortalParser.Parse(LoginHtml("/LoginServlet"),Origin).Login&&NautaSession.ReadSavedPage(SavedOnline(),"test@nauta.com.cu")!=null,"Un timeout contamina el siguiente documento válido");
            });
            Check("HTML malformado se rechaza con límite de CPU sin enviar login",delegate{
                foreach(string fragment in new[]{"<form>","<script>","<!--"}){
                    var html=new StringBuilder();for(int i=0;i<10000;i++)html.Append(fragment);
                    var clock=System.Diagnostics.Stopwatch.StartNew();var page=PortalParser.Parse(html.ToString(),Origin);
                    Assert(!page.Login&&page.Fatal&&page.Error.Contains("límite"),"HTML hostil debe rechazarse de forma controlada");
                    Assert(clock.ElapsedMilliseconds<2500,"Una página malformada no debe bloquear el analizador");
                }
            });
            Check("Importación y respuesta de tiempo rechazan HTML costoso",delegate{
                var html=new StringBuilder();for(int i=0;i<10000;i++)html.Append("<form>");
                var clock=System.Diagnostics.Stopwatch.StartNew();
                Assert(NautaSession.ReadSavedPage("<!-- saved from url=(0060)https://secure.etecsa.net:8443/web/online.do -->"+html,"test@nauta.com.cu")==null,"No guardar contexto de HTML hostil");
                Assert(clock.ElapsedMilliseconds<2500,"Importación debe terminar en tiempo acotado");
                html.Clear();for(int i=0;i<10000;i++)html.Append("<tr>");clock.Restart();var reading=AccountTime.Parse(html.ToString());
                Assert(!reading.Remaining.HasValue&&reading.Note.Contains("límite")&&clock.ElapsedMilliseconds<2500,"Contador rechaza filas sin cierre de forma controlada");
            });
            Check("Lectura del HTML desde un único archivo limita bytes y respeta UTF8",delegate{
                string path=Path.Combine(Path.GetTempPath(),"NautaPageTest-"+Guid.NewGuid().ToString("N")+".html");
                try{
                    File.WriteAllText(path,"Página sintética: ñ",Encoding.UTF8);Assert(BoundedInput.ReadPage(path)=="Página sintética: ñ","Conservar UTF8 y detectar BOM");
                    File.WriteAllBytes(path,new byte[BoundedInput.MaximumBytes+1]);bool rejected=false;
                    try{BoundedInput.ReadPage(path);}catch(ArgumentException){rejected=true;}Assert(rejected,"Rechazar tamaño mayor del límite antes de importar");
                }finally{if(File.Exists(path))File.Delete(path);}
            });
            Check("Estadísticas cuentan episodios y AUTO solo tras confirmar Internet",delegate{
                using(var test=new Scenario()){
                    test.Internet=true;test.Cycle();test.Internet=false;test.Cycle();Assert(test.Engine.Metrics.ConnectionDrops==0,"Cuenta una sola sonda fallida como caída");test.Cycle();
                    Assert(test.Engine.Metrics.ConnectionDrops==1&&test.Engine.Metrics.AutoLoginAttempts==1&&test.Engine.Metrics.AutoLoginSuccesses==0,"Confunde aceptación de Nauta con Internet disponible");
                    string session=test.Engine.Settings.ProtectedSession;test.Cycle();test.Cycle();Assert(test.Portal.Logins==1&&test.Engine.Settings.ProtectedSession==session,"Repite login o descarta contador mientras espera la salida de Internet");
                    test.Internet=true;test.Cycle();test.Cycle();var data=test.Engine.Metrics;
                    Assert(data.ConnectionDrops==1&&data.ConnectionRecoveries==1&&data.AutoLoginAttempts==1&&data.AutoLoginSuccesses==1,"Duplica estados o no atribuye recuperación confirmada");
                    test.Internet=false;test.Cycle();test.Cycle();Assert(test.Engine.Metrics.ConnectionDrops==2&&test.Portal.Logins==1,"Un login ya recuperado oculta una nueva caída o elimina la espera entre autenticaciones");
                }
            });
            Check("Estadísticas excluyen pausa e inicio offline y conservan el comienzo",delegate{
                var stats=new ServiceStatistics();stats.Begin();var start=stats.StartedUtc;stats.Drop();stats.Attempt();stats.Accepted();stats.Healthy();stats.Suspend();stats.Drop();stats.Begin();
                Assert(stats.Drops==0&&stats.Recoveries==0&&stats.AutoAttempts==1&&stats.AutoSuccesses==1&&stats.StartedUtc==start,"Cuenta inicio offline/pausa o reinicia el periodo al reanudar");
                stats.Healthy();stats.Drop();stats.Drop();stats.Healthy();Assert(stats.Drops==1&&stats.Recoveries==1,"Cuenta cada aviso dentro de una misma caída");
            });
            Check("Login rechazado o importación manual no cuentan como AUTO efectivo",delegate{
                var stats=new ServiceStatistics();stats.Begin();stats.Healthy();stats.Drop();stats.Attempt();stats.ForgetAuto();stats.Healthy();stats.Drop();stats.Attempt();stats.Accepted();stats.ForgetAuto();stats.Healthy();
                Assert(stats.AutoAttempts==2&&stats.AutoSuccesses==0&&stats.Recoveries==2,"Atribuye recuperación manual o rechazo a un AUTO efectivo");
            });
            Check("Fallo del contador tras login no impide recuperar Internet",delegate{
                using(var test=new Scenario()){
                    var services=(EngineNetwork)typeof(Engine).GetField("network",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(test.Engine);services.CaptureSession=(form,response,user)=>{throw new IOException("fake-secret-counter");};
                    test.Portal.OnLogin=(form,user,password,token)=>{test.Internet=true;return new PageResponse{Code=200,Uri=new Uri(Origin,"/web/online.do"),Body=OnlineHtml()};};
                    test.Cycle();test.Cycle();Assert(test.Engine.Current.Light==Light.Green&&test.Engine.Metrics.AutoLoginSuccesses==1,"Un error auxiliar deja rojo un login efectivo");
                    string log=File.ReadAllText(Path.Combine(test.DirectoryPath,"eventos.log"));Assert(log.Contains("IOException")&&log.Contains("guardar contador")&&!log.Contains("fake-secret-counter"),"Oculta fase/tipo o filtra el secreto del error");
                }
            });
            Check("Error después del POST vuelve a verde sin Comprobar ahora",delegate{
                using(var test=new WorkerScenario(true)){
                    test.Connected=false;test.Portal.OnLogin=(form,user,password,token)=>{test.Connected=true;throw new IOException("fake-sensitive-url-CSRF");};
                    bool sawCheck=false;test.Engine.StatusChanged+=delegate{if(test.Engine.Current.Message=="Comprobando Internet tras login")sawCheck=true;};
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green,6500);
                    Assert(sawCheck&&test.Portal.Logins==1&&test.Engine.Metrics.AutoLoginAttempts==1&&test.Engine.Metrics.AutoLoginSuccesses==0,"No recupera por sí solo o atribuye un POST sin confirmación como efectivo");
                }
            });
            Check("Error de verificación conserva AUTO aceptado para la siguiente comprobación",delegate{
                using(var test=new WorkerScenario(true)){
                    test.Connected=false;bool probeFailed=false;test.OnInternet=token=>{if(test.Portal.Logins==0)return false;if(!probeFailed){probeFailed=true;throw new InvalidDataException("fake-secret");}return true;};
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green,6500);
                    Assert(test.Portal.Logins==1&&test.Engine.Metrics.AutoLoginSuccesses==1,"Pierde la confirmación de Nauta o necesita un clic manual tras error de sonda");
                }
            });
            Check("Guardar configuración reintenta bloqueo temporal sin perder datos",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaSharing-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);var value=new AppSettings{ProtectedPassword=SettingsStore.Protect("fake-password")};store.Save(value);int calls=0;
                    store.ReplaceFile=(source,destination)=>{if(++calls<3)throw new SharingFailure();File.Replace(source,destination,null);};value.IndicatorX=77;store.Save(value);
                    Assert(calls==3&&store.Load().IndicatorX==77&&SettingsStore.Unprotect(store.Load().ProtectedPassword)=="fake-password","Pierde actualización o credenciales ante bloqueo transitorio");
                }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Guardar configuración limita reintentos y conserva original si falla",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaSharing-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);var value=new AppSettings{IndicatorX=10};store.Save(value);int calls=0;store.ReplaceFile=(source,destination)=>{calls++;throw new SharingFailure(1175);};value.IndicatorX=11;bool stopped=false;
                    try{store.Save(value);}catch(IOException){stopped=true;}
                    Assert(stopped&&calls==5&&store.Load().IndicatorX==10,"Reintenta indefinidamente o borra la configuración anterior");
                }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Guardar configuración no reintenta fallo de disco no transitorio",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaSharing-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);var value=new AppSettings();store.Save(value);int calls=0;store.ReplaceFile=(source,destination)=>{calls++;throw new SharingFailure(112);};value.IndicatorX=4;try{store.Save(value);}catch(IOException){}
                    Assert(calls==1&&store.Load().IndicatorX==-1,"Oculta un fallo permanente de disco o sustituye el original");
                }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Sin enlace físico no espera DNS ni envía login aunque la VPN figure activa",delegate{
                using(var test=new Scenario()){
                    test.PhysicalReady=false;test.Internet=true;test.Cycle();
                    Assert(test.Engine.Current.Light==Light.Yellow&&test.Engine.Current.Message=="Sin conexión de red"&&test.InternetChecks==0&&test.DirectChecks==0&&test.Portal.Logins==0&&test.Portal.TimeQueries==0,"Espera sondas o confunde la VPN con el cable conectado");
                    test.PhysicalReady=true;test.Internet=false;test.Cycle();test.PhysicalReady=false;test.Cycle();
                    var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(test.Engine);
                    Assert(retry.Failures==0&&test.InternetChecks==1,"Un enlace ausente deja pendiente para siempre la segunda comprobación rápida");
                }
            });
            Check("Cambio de red cancela petición antigua y no publica su verde tardío",delegate{
                using(var entered=new ManualResetEvent(false))using(var canceled=new ManualResetEvent(false))using(var test=new WorkerScenario()){
                    int greens=0;test.Engine.StatusChanged+=delegate{if(test.Engine.Current.Light==Light.Green)Interlocked.Increment(ref greens);};
                    test.OnInternet=token=>{entered.Set();token.WaitHandle.WaitOne(5000);if(token.IsCancellationRequested)canceled.Set();return true;};
                    test.Engine.Start();Assert(entered.WaitOne(2000),"No inició la petición simulada");test.Physical=false;
                    var watch=System.Diagnostics.Stopwatch.StartNew();test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Message=="Sin conexión de red");
                    Assert(canceled.WaitOne(0)&&greens==0&&watch.ElapsedMilliseconds<1500,"Espera el timeout antiguo o deja verde después de quitar el enlace");
                }
            });
            Check("Reconectar enlace despierta vigilancia sin esperar quince segundos",delegate{
                using(var test=new WorkerScenario()){
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green);test.WaitIdle();test.Physical=false;test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Message=="Sin conexión de red");test.WaitIdle();
                    test.Physical=true;var watch=System.Diagnostics.Stopwatch.StartNew();test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Light==Light.Green);
                    Assert(watch.ElapsedMilliseconds<1500&&test.InternetChecks>=2,"Reconexionar sigue esperando el intervalo normal");
                }
            });
            Check("Recuperación breve reintenta en dos segundos sin necesitar otro evento",delegate{
                using(var test=new WorkerScenario()){
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green);test.WaitIdle();test.Connected=false;test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Message=="Verificando caída");test.WaitIdle();
                    test.Connected=true;var watch=System.Diagnostics.Stopwatch.StartNew();test.WaitFor(()=>test.Engine.Current.Light==Light.Green,4000);
                    Assert(watch.ElapsedMilliseconds<3500&&test.InternetChecks>=3,"La red lista después del evento espera quince segundos más");
                }
            });
            Check("Pérdida ICMP limitada a una muestra cada 5 s y ventana de 20",delegate{
                var sampler=new LossMonitor();var data=new Telemetry();
                var target=new ConnectionCheck{Interface=new NetworkLink{Index=1},ProbeAddress=IPAddress.Parse("192.0.2.1")};
                sampler.Select(target,data);
                Assert(sampler.Take(0)!=null&&sampler.Take(4.999)==null&&sampler.Take(5)!=null,"Frecuencia de muestreo excesiva");
                int generation=sampler.Generation;
                sampler.Record(generation,false,data);
                for(int i=0;i<3;i++)sampler.Record(generation,true,data);
                sampler.Record(generation,null,data);
                Assert(data.LossSamples==4&&data.LossText=="—","Contó un error local o mostró resultados prematuros");
                sampler.Select(target,data);
                sampler.Record(generation,true,data);
                Assert(data.LossText=="20 %","No conserva las muestras entre comprobaciones");
                for(int i=0;i<15;i++)sampler.Record(generation,true,data);
                Assert(data.LossText=="5 %","Porcentaje incorrecto");
                sampler.Record(generation,null,data);
                Assert(data.LossText=="—"&&data.LostPackets==1,"Un error local deja visible una lectura antigua o suma pérdida");
                sampler.Record(generation,true,data);
                Assert(data.LossSamples==20&&data.LossText=="0 %","No retiró la muestra más antigua");
                target.Interface.Index=2;sampler.Select(target,data);sampler.Record(generation,true,data);
                Assert(data.LossSamples==0,"Aceptó una respuesta de la interfaz anterior");
                for(int i=0;i<20;i++)sampler.Record(sampler.Generation,false,data);
                Assert(data.LossText=="—","Un destino sin respuestas ICMP aparece como pérdida total");
                target.ProbeAddress=IPAddress.Parse("192.0.2.2");sampler.Select(target,data);
                Assert(data.LossSamples==0,"Mezcló muestras de distintos destinos");
            });
            Check("ICMP nunca cambia el estado de Internet y se desactiva al pausar",delegate{
                string path=Path.Combine(Path.GetTempPath(),"AutoNautaEcho-"+Guid.NewGuid().ToString("N"));
                int calls=0,now=0;
                var link=new NetworkLink{Index=2,Name="Prueba"};
                var engine=new Engine(new SettingsStore(path),true,new EngineNetwork{
                    PhysicalReady=()=>true,NowSeconds=()=>now,
                    Internet=t=>new ConnectionCheck{Connected=true,Interface=link,LatencyMs=77,ProbeAddress=IPAddress.Loopback},
                    Echo=ip=>{Interlocked.Increment(ref calls);return false;}
                });
                try{
                    engine.Start();
                    var cycle=typeof(Engine).GetMethod("Cycle",BindingFlags.NonPublic|BindingFlags.Instance);
                    cycle.Invoke(engine,new object[]{CancellationToken.None});
                    engine.SampleLoss();engine.SampleLoss();
                    Assert(SpinWait.SpinUntil(()=>engine.Metrics.LossSamples==1,2000)&&calls==1&&engine.Current.Light==Light.Green,"Un timeout ICMP afectó Internet o se duplicó la prueba");
                    engine.SetLossMonitoring(false);now=5;engine.SampleLoss();
                    Assert(!new SettingsStore(path).Load().MeasureLoss&&engine.Metrics.LossSamples==0&&engine.Metrics.LatencyMs==77,"Desactivar el ping borró la latencia o no guardó el ajuste");
                    engine.SetLossMonitoring(true);cycle.Invoke(engine,new object[]{CancellationToken.None});
                    engine.Pause();engine.SampleLoss();Thread.Sleep(50);
                    Assert(calls==1&&engine.Metrics.LossSamples==0,"Se midió en pausa o con la opción desactivada");
                }finally{engine.Shutdown();foreach(string file in Directory.GetFiles(path))File.Delete(file);Directory.Delete(path);}
            });
            Check("Latencia solo del destino con una respuesta comprobada",delegate{
                var result=Connectivity.CheckCurrent((host,token)=>new[]{IPAddress.Loopback},ip=>new NetworkLink(),
                    (uri,ip,link,token)=>uri.Host.Contains("gstatic")?new PageResponse{Code=500,ConnectMs=5}:new PageResponse{Code=200,Body="Microsoft Connect Test",ConnectMs=87},CancellationToken.None);
                Assert(result.Connected&&result.LatencyMs==87&&result.LatencyHost=="www.msftconnecttest.com","Usó la latencia de una prueba fallida");
                using(var test=new WorkerScenario()){
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green);
                    Assert(test.Engine.Metrics.LatencyMs==83,"No muestra la medición");
                    test.Physical=false;test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Message=="Sin conexión de red");
                    Assert(!test.Engine.Metrics.LatencyMs.HasValue,"Muestra latencia antigua sin enlace");
                }
            });
            Check("Historial de caídas agrupa fallos y distingue pausas y reinicios",delegate{
                using(var test=new Scenario()){
                    test.PhysicalReady=false;test.Cycle();
                    Assert(test.Engine.OutageReport().Contains("Sin interrupciones"),"El arranque sin red cuenta como caída");
                    test.PhysicalReady=true;test.Internet=true;test.Cycle();
                    test.PhysicalReady=false;test.Cycle();test.Cycle();
                    Assert(test.Engine.OutageReport().Contains("En curso"),"No muestra la caída en curso");
                    Assert(new OutageHistory(test.DirectoryPath).Report(0).Contains("Sin seguimiento"),"Después de un reinicio sigue midiendo una caída");
                    test.PhysicalReady=true;test.Cycle();
                    test.PhysicalReady=false;test.Cycle();test.Engine.Pause();
                    var report=new OutageHistory(test.DirectoryPath).Report(0);
                    Assert(report.Contains("Caídas registradas  2")&&report.Contains("Recuperaciones  1")&&report.Contains("Vigilancia detenida")&&!report.Contains("En curso"),"Pausa contada como recuperación o historial duplicado");
                }
            });
            Check("Historial limita los registros, mide duración y reconoce AUTO",delegate{
                using(var test=new Scenario()){
                    var history=new OutageHistory(test.DirectoryPath);
                    for(int i=0;i<101;i++){history.Begin(false,100);history.Finish(161,true,i==100);}
                    string report=new OutageHistory(test.DirectoryPath).Report(300);
                    Assert(report.Contains("Caídas registradas  100")&&report.Contains("01:41:40")&&report.Contains("00:01:01")&&report.Contains("Recuperada con AUTO"),"Límite o duración incorrectos");
                    Assert(!report.Contains("@")&&!report.Contains("192.0.2."),"Datos personales en el historial");
                }
            });
            Check("Actividad, error de lectura y aviso tardío protegen del cierre",delegate{
                var policy=new IdlePolicy();policy.Reset(0);
                Assert(policy.Evaluate(0,9999,9999)==IdleAction.None,"Cierra por defecto");
                policy.Reset(0);
                Assert(policy.Evaluate(15,840,840)==IdleAction.Warn&&policy.Evaluate(15,900,2)==IdleAction.None,"No canceló por actividad");
                Assert(policy.Evaluate(15,1900,1002)==IdleAction.Warn&&policy.Evaluate(15,1959,1061)==IdleAction.None,"No concedió el minuto tras aviso tardío");
                Assert(policy.Evaluate(15,1960,null)==IdleAction.None&&policy.Evaluate(15,1961,1063)==IdleAction.None,"Cierra sin información de Windows");
                Assert(policy.Evaluate(1,5000,5000)==IdleAction.None,"Acepta valor inválido");
            });
            Check("Inactividad respeta reanudación, avisa y cierra una sola vez",delegate{
                int now=0,notices=0;
                using(var test=new WorkerScenario(true,()=>Volatile.Read(ref now),()=>10000)){
                    test.Engine.ImportSessionHtml(SavedOnline());
                    test.Engine.TimeNotice+=message=>Interlocked.Increment(ref notices);
                    test.Engine.ConfigureIdle(15);test.Engine.Start();
                    test.WaitFor(()=>test.Engine.Current.Light==Light.Green);test.WaitIdle();
                    Interlocked.Exchange(ref now,840);test.Engine.CheckNow();test.WaitFor(()=>notices==1);test.WaitIdle();
                    int probes=test.InternetChecks;
                    Interlocked.Exchange(ref now,900);test.Engine.ResumeFromSleep();test.WaitFor(()=>test.InternetChecks>probes);test.WaitIdle();
                    Assert(test.Engine.Running&&test.Portal.Logouts==0,"Cierra al reanudar");
                    Interlocked.Exchange(ref now,1740);test.Engine.CheckNow();test.WaitFor(()=>notices==2);test.WaitIdle();
                    Interlocked.Exchange(ref now,1800);test.Engine.CheckNow();test.WaitFor(()=>test.Engine.Current.Message=="Sesión Nauta cerrada");
                    Assert(!test.Engine.Running&&test.Portal.Logouts==1&&test.Portal.Logins==0,"No pausó después del cierre");
                }
            });
            Check("Cierre por inactividad es opcional y conserva el ajuste",delegate{
                using(var test=new Scenario()){
                    Assert(test.Engine.Settings.IdleMinutes==0,"Activado por defecto");
                    test.Engine.ConfigureIdle(120);
                    Assert(new SettingsStore(test.DirectoryPath).Load().IdleMinutes==120,"No se guardó la preferencia");
                    test.Engine.ConfigureIdle(0);
                    Assert(new SettingsStore(test.DirectoryPath).Load().IdleMinutes==0,"No se pudo desactivar");
                }
            });
            Check("Reanudar Windows respeta la pausa y actualiza Internet y contador al vigilar",delegate{
                using(var test=new WorkerScenario(true)){
                    test.Engine.ResumeFromSleep();Thread.Sleep(100);
                    Assert(!test.Engine.Running&&test.InternetChecks==0,"Encendió la vigilancia pausada");
                    test.Engine.ImportSessionHtml(SavedOnline());
                    test.Engine.Start();test.WaitFor(()=>test.Portal.TimeQueries>=2);test.WaitIdle();
                    int checks=test.InternetChecks,queries=test.Portal.TimeQueries;
                    test.Engine.ResumeFromSleep();
                    test.WaitFor(()=>test.InternetChecks>checks&&test.Portal.TimeQueries>queries);
                    Assert(test.Portal.Logins==0,"Despertar causó un login con Internet");
                }
            });
            Check("Diagnóstico DNS requiere que fallen ambas resoluciones",delegate{
                var dnsFailure=Connectivity.CheckCurrent((host,token)=>{throw new IOException("DNS");},ip=>null,(uri,ip,link,token)=>null,CancellationToken.None);
                var partial=Connectivity.CheckCurrent((host,token)=>host.Contains("gstatic")?new[]{IPAddress.Loopback}:new IPAddress[0],ip=>null,(uri,ip,link,token)=>null,CancellationToken.None);
                Assert(dnsFailure.DnsFailed&&!partial.DnsFailed,"Confunde un fallo de ruta con el DNS");
                foreach(bool dns in new[]{false,true})using(var test=new Scenario()){
                    test.DnsFailed=dns;test.RouterInternet=true;test.Cycle();test.Cycle();
                    Assert(test.Engine.Current.Message==(dns?"Fallo de DNS en Windows":"Revisar salida de Windows")&&test.Portal.Logins==0,"Diagnóstico incorrecto al funcionar el router");
                }
            });
            Check("Avisos sin duplicados, umbrales opcionales y recarga",delegate{
                var policy=new TimePolicy();
                Assert(!policy.ShouldNotify(TimeSpan.FromMinutes(61),15)&&policy.ShouldNotify(TimeSpan.FromMinutes(60),15),"Umbral de una hora");
                Assert(!policy.ShouldNotify(TimeSpan.FromMinutes(59),15)&&policy.ShouldNotify(TimeSpan.FromMinutes(30),15),"Duplicado o falta aviso");
                Assert(!policy.ShouldNotify(TimeSpan.FromMinutes(14),3)&&policy.ShouldNotify(TimeSpan.Zero,15),"Máscara de avisos");
                Assert(!policy.ShouldNotify(TimeSpan.FromHours(2),15)&&policy.ShouldNotify(TimeSpan.FromMinutes(4),15)&&!policy.ShouldNotify(TimeSpan.Zero,15),"La recarga no reinicia los avisos");
                Assert(!TimePolicy.AtReserve(TimeSpan.Zero,0)&&!TimePolicy.AtReserve(TimeSpan.Zero,27),"Reserva no válida provoca cierre");
            });
            Check("Avisos y reserva persisten, configuración anterior no cierra sesiones",delegate{
                using(var test=new Scenario()){
                    Assert(test.Engine.Settings.AlertMask==15&&test.Engine.Settings.ReserveMinutes==0,"Valores iniciales incorrectos");
                    test.Engine.ConfigureTime(8,15);
                    var saved=new SettingsStore(test.DirectoryPath).Load();
                    Assert(saved.AlertMask==8&&saved.ReserveMinutes==15,"No conserva preferencias");
                }
            });
            Check("Reserva solo cierra con una lectura nueva válida y deja en pausa",delegate{
                using(var test=new WorkerScenario(true)){
                    test.Portal.TimeAnswer="00:04:00";
                    test.Engine.ImportSessionHtml(SavedOnline());
                    test.Engine.ConfigureTime(15,5);
                    test.Portal.TimeAnswer="errorop";test.Engine.Start();
                    test.WaitFor(()=>test.Portal.TimeQueries>=2);test.WaitIdle();
                    Assert(test.Engine.Running&&test.Portal.Logouts==0,"Cerró usando el valor anterior");
                    test.Portal.TimeAnswer="00:05:01";test.Engine.CheckNow();test.WaitFor(()=>test.Portal.TimeQueries>=3);test.WaitIdle();
                    Assert(test.Portal.Logouts==0,"Cerró antes del límite");
                    test.Portal.TimeAnswer="00:05:00";test.Engine.CheckNow();
                    test.WaitFor(()=>test.Engine.Current.Message=="Sesión Nauta cerrada");
                    Assert(!test.Engine.Running&&test.Portal.Logouts==1&&test.Engine.Settings.ProtectedSession=="","No dejó la sesión cerrada en pausa");
                }
            });
            Check("Aviso con ventana oculta no precisa interfaz ni cierre",delegate{
                using(var test=new Scenario()){
                    int notices=0;test.Engine.TimeNotice+=text=>notices++;
                    test.Portal.TimeAnswer="00:03:00";test.Engine.ImportSessionHtml(SavedOnline());
                    test.Internet=true;test.Engine.CheckNow();test.Cycle();
                    Assert(notices==1&&test.Portal.Logouts==0&&test.Engine.Running,"Aviso perdido, duplicado o cierre involuntario");
                }
            });
            Check("Cambio de red no inicia vigilancia pausada",delegate{
                using(var test=new WorkerScenario()){
                    test.Engine.NotifyNetworkChange();Thread.Sleep(100);
                    Assert(!test.Engine.Running&&test.InternetChecks==0&&test.Engine.Current.Light==Light.Gray,"Un cambio de red enciende la vigilancia pausada");
                }
            });
            Check("Cambio de cable conserva bloqueo y límite de autenticación",delegate{
                using(var test=new WorkerScenario()){
                    test.Engine.Start();test.WaitFor(()=>test.Engine.Current.Light==Light.Green);test.WaitIdle();
                    var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(test.Engine);var login=DateTime.UtcNow;
                    retry.AuthBlocked=true;retry.AuthFailures=3;retry.LastLogin=login;test.Physical=false;test.Engine.NotifyNetworkChange();test.WaitFor(()=>test.Engine.Current.Message=="Sin conexión de red");
                    Assert(retry.AuthBlocked&&retry.AuthFailures==3&&retry.LastLogin==login&&!retry.CanLogin(login),"Desenchufar el cable elimina protecciones de la cuenta");
                }
            });
            Check("Motor cerrado ignora avisos de red tardíos",delegate{
                using(var test=new WorkerScenario()){test.Engine.Shutdown();test.Engine.NotifyNetworkChange();Assert(!test.Engine.Running&&test.InternetChecks==0,"Un aviso tardío reactiva un motor cerrado");}
            });
            Check("Contador Hogar conserva todo el contexto y el CSRF de online",delegate{
                var session=NautaSession.Capture(PortalParser.Parse(LoginHtml("/LoginServlet"),Origin),new PageResponse{Uri=new Uri(Origin,"/web/online.do"),Body=OnlineHtml()},"test@nauta.com.cu");
                Assert(session!=null&&session.Csrf=="online-csrf"&&session.Context.Count==6&&session.Context["ssid"]=="nauta_hogar"&&session.Context["loggerId"]=="logger test@nauta.com.cu"&&session.QueryFields().Count==10,"Pierde campos reales del contador o usa el CSRF anterior");
            });
            Check("Contador no admite otra cuenta ni expresiones ejecutables",delegate{
                Assert(NautaSession.ReadSavedPage(SavedOnline(),"otra@nauta.com.cu")==null,"Importa otra cuenta");
                Assert(NautaSession.ReadSavedPage(SavedOnline().Replace("+\"&domain=\"","+steal()+\"&domain=\""),"test@nauta.com.cu")==null,"Interpreta código de la página");
                Assert(NautaSession.ReadSavedPage(SavedOnline().Replace("&username=test@nauta.com.cu","&username=test@nauta.com.cu&username=otra@nauta.com.cu"),"test@nauta.com.cu")==null,"Admite cuenta duplicada");
            });
            Check("Importación exige página de sesión del origen HTTPS Nauta",delegate{
                Assert(NautaSession.ReadSavedPage(SavedOnline(),"test@nauta.com.cu")!=null&&NautaSession.ReadSavedPage(OnlineHtml(),"test@nauta.com.cu")==null&&NautaSession.ReadSavedPage(SavedOnline().Replace("secure.etecsa.net","evil.test"),"test@nauta.com.cu")==null,"Admite página ajena o sin origen");
            });
            Check("Consulta de contador no admite operaciones extra",delegate{var session=NautaSession.ReadSavedPage(SavedOnline(),"test@nauta.com.cu");session.Context["op"]="logout";Assert(!session.ValidFor("test@nauta.com.cu"),"Admite operar sobre la sesión desde el contador");});
            Check("Caída sin popup HTTP recupera sesión y contador",delegate{
                using(var test=new Scenario()){
                    test.Portal.OnLogin=(form,user,password,token)=>{Assert(user=="test@nauta.com.cu"&&password=="fake-password"&&form.Login,"Envía otro usuario o un formulario no válido");test.Internet=true;return new PageResponse{Code=200,Uri=new Uri(Origin,"/web/online.do"),Body=OnlineHtml()};};
                    test.Cycle();Assert(test.Portal.Logins==0,"Autentica ante un solo fallo");test.Cycle();
                    Assert(test.DirectChecks==1&&test.Portal.Logins==1&&test.Engine.Current.Light==Light.Green&&test.Engine.Metrics.Remaining==AccountTime.ParseDuration("125:09:30")&&test.Portal.LastSession.Csrf=="online-csrf","La ausencia de popup sigue impidiendo recuperar login o contador");
                }
            });
            Check("Fallo VPN con Internet físico no inicia sesión",delegate{using(var test=new Scenario()){test.RouterInternet=true;test.Cycle();test.Cycle();Assert(test.Portal.Logins==0&&test.Engine.Current.Light==Light.Yellow&&test.DirectChecks==1,"Reautentica cuando el router ya tiene Internet");}});
            Check("Internet funcional no consulta login ni sonda física",delegate{using(var test=new Scenario()){test.Internet=true;test.Cycle();test.Cycle();Assert(test.Portal.Logins==0&&test.DirectChecks==0&&test.Engine.Current.Light==Light.Green,"Hace reconexiones innecesarias");}});
            Check("MAN sigue detectando portal sin enviar login",delegate{using(var test=new Scenario()){test.Engine.SetAutoLogin(false);test.Cycle();test.Cycle();Assert(test.Portal.Logins==0&&test.Engine.Current.Message=="Login automático desactivado","MAN envía credenciales de login");}});
            Check("Usuario ya conectado no bloquea permanentemente AUTO",delegate{using(var test=new Scenario()){test.Captive=CaptiveState.LoginRequired;test.Portal.LoginAnswer="<script>alert('El usuario ya está conectado');</script>";test.Cycle();var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test.Engine);Assert(test.Portal.Logins==1&&!retry.AuthBlocked&&test.Engine.Current.Message=="Sesión Nauta en uso","Un estado transitorio desactiva AUTO");test.Cycle();Assert(test.Portal.Logins==1,"Repite login sin esperar");}});
            Check("Vincular contador verifica Nauta y guarda solo contexto protegido",delegate{using(var test=new Scenario()){test.Engine.ImportSessionHtml(SavedOnline());Assert(test.Portal.Logins==0&&test.Portal.TimeQueries==1&&test.Engine.Metrics.Remaining.HasValue,"Importar inicia login o no consulta contador");string file=File.ReadAllText(Path.Combine(test.DirectoryPath,"config.json"));Assert(!file.Contains("online-csrf")&&!file.Contains("12345678abcdef")&&test.Engine.Settings.ProtectedSession.Length>0,"Guarda tokens sin protección");}});
            Check("Importación fallida conserva el contador existente",delegate{using(var test=new Scenario()){test.Engine.ImportSessionHtml(SavedOnline());string previous=test.Engine.Settings.ProtectedSession;test.Portal.TimeAnswer="errorop";bool rejected=false;try{test.Engine.ImportSessionHtml(SavedOnline());}catch(ArgumentException){rejected=true;}Assert(rejected&&test.Engine.Settings.ProtectedSession==previous&&test.Engine.Metrics.Remaining.HasValue&&test.Portal.Logins==0,"Una importación inválida pierde la sesión o autentica");}});
            Check("Sin VPN verifica Internet por la ruta física del sistema",delegate{
                var lan=new NetworkLink{Name="Ethernet",Index=10,LocalIp=System.Net.IPAddress.Parse("192.0.2.10")};int calls=0;
                var result=Connectivity.CheckCurrent((host,token)=>new[]{System.Net.IPAddress.Parse("198.51.100.1")},address=>lan,(uri,address,link,token)=>{calls++;Assert(link==lan&&uri.Scheme=="https"&&uri.Host=="www.gstatic.com","No sigue la salida directa HTTPS");return new PageResponse{Code=204,Body=""};},CancellationToken.None);
                Assert(result.Connected&&result.Interface==lan&&calls==1,"Exige una VPN aunque haya Internet directo");
            });
            Check("Con VPN conserva la ruta del sistema sin forzar la LAN",delegate{
                var tunnel=new NetworkLink{Name="Tunel",Index=42};var result=Connectivity.CheckCurrent((host,token)=>new[]{System.Net.IPAddress.Parse("198.51.100.2")},address=>tunnel,(uri,address,link,token)=>{Assert(link==tunnel,"Evita la salida seleccionada por Windows");return new PageResponse{Code=204,Body=""};},CancellationToken.None);Assert(result.Connected&&result.Interface==tunnel,"No comprueba la salida del túnel");
            });
            Check("Sin ruta no envía sondas ni declara conexión",delegate{int sent=0;var result=Connectivity.CheckCurrent((host,token)=>new[]{System.Net.IPAddress.Parse("198.51.100.3")},address=>null,(uri,address,link,token)=>{sent++;return new PageResponse{Code=204,Body=""};},CancellationToken.None);Assert(!result.Connected&&sent==0,"Envia por una interfaz desconocida");});
            Check("Ruta directa con portal cautivo no da verde",delegate{var result=Connectivity.CheckCurrent((host,token)=>new[]{System.Net.IPAddress.Parse("198.51.100.4")},address=>new NetworkLink{Index=10},(uri,address,link,token)=>new PageResponse{Code=200,Body="<form>login</form>"},CancellationToken.None);Assert(!result.Connected,"Confunde un portal con Internet");});
            Check("Cancelar la comprobación actual impide trabajo y resultados tardíos",delegate{
                using(var stop=new CancellationTokenSource()){stop.Cancel();bool canceled=false;try{Connectivity.CheckCurrent((host,token)=>{throw new Exception("No debe resolver");},address=>null,(uri,address,link,token)=>null,stop.Token);}catch(OperationCanceledException){canceled=true;}Assert(canceled,"Ignora cancelación inicial");}
                using(var stop=new CancellationTokenSource()){bool canceled=false;try{Connectivity.CheckCurrent((host,token)=>new[]{System.Net.IPAddress.Parse("198.51.100.5")},address=>new NetworkLink{Index=10},(uri,address,link,token)=>{stop.Cancel();return new PageResponse{Code=204,Body=""};},stop.Token);}catch(OperationCanceledException){canceled=true;}Assert(canceled,"Publica verde después de cancelar");}
            });
            Check("Fallo temporal del contador no invalida la sesión",delegate{Assert(!AccountTime.SessionExpired(503,"FAILURE")&&!AccountTime.SessionExpired(500,"error temporal")&&!AccountTime.SessionExpired(200,"respuesta inesperada")&&AccountTime.SessionExpired(200,"FAILURE")&&AccountTime.SessionExpired(401,""),"Confunde fallo temporal con sesión terminada");});
            Check("DNS cache evita consultas repetidas y caduca",delegate{int calls=0;double now=0;var cache=new AddressCache((host,token)=>{calls++;return new System.Net.IPAddress[]{System.Net.IPAddress.Parse("192.0.2.1")};},()=>now);cache.Get("example.test",CancellationToken.None);now=119;cache.Get("example.test",CancellationToken.None);Assert(calls==1,"Repite DNS en estado estable");now=121;cache.Get("example.test",CancellationToken.None);Assert(calls==2,"No renueva DNS caducado");cache.Invalidate("example.test");cache.Get("example.test",CancellationToken.None);Assert(calls==3,"Un fallo no invalida el cache");});
            Check("Cambio de red durante DNS no conserva resultado viejo",delegate{int calls=0;AddressCache cache=null;cache=new AddressCache((host,token)=>{calls++;if(calls==1)cache.Clear();return new System.Net.IPAddress[]{System.Net.IPAddress.Parse("192.0.2.1")};},()=>0);cache.Get("example.test",CancellationToken.None);cache.Get("example.test",CancellationToken.None);Assert(calls==2,"Guarda DNS de la red anterior");});
            Check("Cancelación se respeta incluso con DNS cacheado",delegate{var cache=new AddressCache((host,token)=>new System.Net.IPAddress[]{System.Net.IPAddress.Loopback},()=>0);cache.Get("test",CancellationToken.None);using(var cancel=new CancellationTokenSource()){cancel.Cancel();bool stopped=false;try{cache.Get("test",cancel.Token);}catch(OperationCanceledException){stopped=true;}Assert(stopped,"Una lectura cacheada ignora la pausa");}});
            Check("Timeout TLS no bloquea la cuenta como certificado inválido",delegate{var timed=new NetworkFailure("test",new RequestTimeoutException(new System.Security.Authentication.AuthenticationException("handshake abortado")));var invalid=new NetworkFailure("test",new System.Security.Authentication.AuthenticationException("certificado inválido"));Assert(!timed.Certificate&&invalid.Certificate,"Clasifica una espera agotada como error permanente de certificado");});
            Check("Inicio Windows por defecto y preferencia desactivada conservada",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaStartup-"+Guid.NewGuid().ToString("N"));
                try{var store=new SettingsStore(dir);Assert(store.Load().StartWithWindows,"Nueva cuenta sin inicio por defecto");File.WriteAllText(store.ConfigPath,"{\"AutoLoginEnabled\":false}");var settings=store.Load();Assert(settings.StartWithWindows&&!settings.AutoLoginEnabled,"Migración pierde valor por defecto o modo MAN");settings.StartWithWindows=false;store.Save(settings);Assert(!store.Load().StartWithWindows,"Pierde desactivación al reiniciar");}
                finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Inicio Windows cita ruta, actualiza y elimina solo su entrada",delegate{
                string keyPath=@"Software\AutoNautaTests\"+Guid.NewGuid().ToString("N");
                try{
                    var startup=new WindowsStartup(Path.Combine(Path.GetTempPath(),"Carpeta con espacios","AutoNauta.exe"),keyPath);
                    Assert(startup.Command.StartsWith("\"")&&startup.Command.EndsWith("\" --startup"),"Ruta sin comillas o arranque no silencioso");
                    using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyPath)){key.SetValue("OtroPrograma","conservar");key.SetValue(WindowsStartup.ValueName,"ruta antigua");}
                    startup.Apply(true);startup.Apply(true);
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))Assert((string)key.GetValue(WindowsStartup.ValueName)==startup.Command,"No actualiza ruta portátil");
                    startup.Apply(false);startup.Apply(false);
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))Assert(key.GetValue(WindowsStartup.ValueName)==null&&(string)key.GetValue("OtroPrograma")=="conservar","Elimina registro ajeno o deja inicio habilitado");
                }finally{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(keyPath,false);}
            });
            Check("Fallo al guardar inicio Windows revierte registro y preferencia",delegate{
                string keyPath=@"Software\AutoNautaTests\"+Guid.NewGuid().ToString("N");
                try{
                    var startup=new WindowsStartup(Path.Combine(Path.GetTempPath(),"AutoNauta.exe"),keyPath);var settings=new AppSettings();bool saveFailed=false;
                    using(var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(keyPath))key.SetValue(WindowsStartup.ValueName,@"%LOCALAPPDATA%\anterior.exe",Microsoft.Win32.RegistryValueKind.ExpandString);
                    try{startup.ChangePreference(settings,false,delegate{throw new IOException("Fallo ficticio");});}catch(IOException){saveFailed=true;}
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))Assert(saveFailed&&settings.StartWithWindows&&key.GetValueKind(WindowsStartup.ValueName)==Microsoft.Win32.RegistryValueKind.ExpandString&&(string)key.GetValue(WindowsStartup.ValueName,null,Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames)==@"%LOCALAPPDATA%\anterior.exe","No restaura estado anterior");
                    bool saved=false;startup.ChangePreference(settings,false,delegate{saved=true;});Assert(saved&&!settings.StartWithWindows,"No guarda desactivación");
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))Assert(key.GetValue(WindowsStartup.ValueName)==null,"No elimina arranque tras guardar");
                    try{startup.ChangePreference(settings,true,delegate{throw new IOException("Fallo ficticio");});}catch(IOException){}
                    using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(keyPath))Assert(!settings.StartWithWindows&&key.GetValue(WindowsStartup.ValueName)==null,"Crea arranque tras fallo al habilitar");
                }finally{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(keyPath,false);}
            });
            Check("Configuración sin cambios no vuelve a escribir disco",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaSave-"+Guid.NewGuid().ToString("N"));try{var store=new SettingsStore(dir);var settings=new AppSettings();store.Save(settings);var stamp=File.GetLastWriteTimeUtc(store.ConfigPath);Thread.Sleep(25);store.Save(settings);Assert(File.GetLastWriteTimeUtc(store.ConfigPath)==stamp,"Reescribe configuración idéntica");settings.IndicatorPinned=true;store.Save(settings);Assert(store.Load().IndicatorPinned,"El cache pierde una preferencia modificada");}finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}});
            Check("Registros acotados conservan archivos ajenos",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaLogs-"+Guid.NewGuid().ToString("N"));try{var store=new SettingsStore(dir);for(int i=1;i<=6;i++)File.WriteAllText(Path.Combine(dir,"eventos-2024010"+i+"-000000000.log"),"old");string unrelated=Path.Combine(dir,"eventos-mis-notas.log");File.WriteAllText(unrelated,"keep");File.WriteAllText(Path.Combine(dir,"eventos.log"),new string('x',513*1024));store.Log(new Status(Light.Gray,"test","test"));int count=0;foreach(string file in Directory.GetFiles(dir,"eventos-*.log"))if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),@"^eventos-\d{8}-\d{9}\.log$"))count++;Assert(count<=4&&File.ReadAllText(unrelated)=="keep","Registro ilimitado o borrado de archivo ajeno");}finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}});
            Check("Cerrar motor libera el evento y es idempotente",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaClose-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);try{var handle=(AutoResetEvent)typeof(Engine).GetField("wake",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(engine);engine.Shutdown();engine.Shutdown();bool closed=false;try{handle.WaitOne(0);}catch(ObjectDisposedException){closed=true;}Assert(closed,"Deja abierto un recurso nativo al cerrar");}finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}});
            Check("Comprobar ahora no espera por el ciclo de red",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaWake-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);var gate=typeof(Engine).GetField("cycleGate",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(engine);using(var entered=new ManualResetEvent(false))using(var release=new ManualResetEvent(false)){var thread=new Thread(()=>{lock(gate){entered.Set();release.WaitOne(2000);}});try{engine.Start();thread.Start();entered.WaitOne();var watch=System.Diagnostics.Stopwatch.StartNew();engine.CheckNow();Assert(watch.ElapsedMilliseconds<250,"La acción queda bloqueada por una petición de red");}finally{release.Set();thread.Join();engine.Shutdown();foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}}});
            Check("Handshake lento tiene límite total sin omitir HTTPS",delegate{
                var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,8443);listener.Start();
                using(var stop=new ManualResetEvent(false)){
                    var server=new Thread(()=>{try{using(var accepted=listener.AcceptTcpClient())stop.WaitOne(2000);}catch(System.Net.Sockets.SocketException){}});server.IsBackground=true;server.Start();
                    try{int index=0;foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())if(nic.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Loopback)index=nic.GetIPProperties().GetIPv4Properties().Index;
                        string redirect;bool timed=false;var watch=System.Diagnostics.Stopwatch.StartNew();try{PinnedHttp.Send(PortalClient.Home,System.Net.IPAddress.Loopback,new NetworkLink{Index=index,LocalIp=System.Net.IPAddress.Loopback},null,new System.Net.CookieContainer(),CancellationToken.None,out redirect,350);}catch(RequestTimeoutException){timed=true;}
                        Assert(timed&&watch.ElapsedMilliseconds<1800,"La negociación TLS puede quedarse bloqueada");
                    }finally{stop.Set();listener.Stop();server.Join(2500);}
                }
            });
            Check("Guardar misma cuenta conserva contador; cambiarla lo elimina",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaTests-"+Guid.NewGuid().ToString("N"));var store=new SettingsStore(dir);string session=SettingsStore.Protect("session-test");store.Save(new AppSettings{Username="test@nauta.com.cu",ProtectedPassword=SettingsStore.Protect("test-password"),ProtectedSession=session});var engine=new Engine(store,true);try{engine.SaveAccount("test@nauta.com.cu","");Assert(engine.Settings.ProtectedSession==session,"Guardar sin cambiar cuenta perdió el contador");engine.SaveAccount("nueva@nauta.com.cu","new-test-password");Assert(engine.Settings.ProtectedSession==""&&engine.Metrics.Remaining==null,"Una cuenta nueva conservaría datos de la anterior");}finally{engine.Shutdown();foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}});
            Check("Velocidad real usa deltas y segundos transcurridos",delegate{var sample=new RateMonitor();sample.Sample(new List<TrafficCounter>{new TrafficCounter{Id="eth",Received=1000,Sent=2000}},10);var rate=sample.Sample(new List<TrafficCounter>{new TrafficCounter{Id="eth",Received=5000,Sent=3000}},12);Assert(rate.RatesReady&&rate.DownloadBytesPerSecond==2000&&rate.UploadBytesPerSecond==500,"Velocidad incorrecta");});
            Check("Reinicio de contador e interfaz nueva no disparan velocidad",delegate{var sample=new RateMonitor();sample.Sample(new List<TrafficCounter>{new TrafficCounter{Id="eth",Received=10000,Sent=5000}},1);var rate=sample.Sample(new List<TrafficCounter>{new TrafficCounter{Id="eth",Received=10,Sent=5},new TrafficCounter{Id="wifi",Received=9000000,Sent=1000000}},2);Assert(rate.DownloadBytesPerSecond==0&&rate.UploadBytesPerSecond==0,"Muestra tráfico inventado al reiniciar o conectar una interfaz");});
            Check("No suma la VPN junto a la interfaz física",delegate{Assert(RateMonitor.IsPhysical(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,"Realtek PCIe GbE")&&!RateMonitor.IsPhysical(System.Net.NetworkInformation.NetworkInterfaceType.Ethernet,"WireGuard Tunnel")&&!RateMonitor.IsPhysical(System.Net.NetworkInformation.NetworkInterfaceType.Tunnel,"VPN"),"Cuenta tráfico del túnel dos veces");});
            Check("Horas de Nauta pueden superar un día",delegate{var time=AccountTime.ParseDuration("125:09:30");Assert(time.HasValue&&time.Value.TotalHours>125&&RateMonitor.TimeText(time)=="125h 09m"&&AccountTime.ParseDuration("02:60:00")==null,"Duración inválida o truncada");});
            Check("Cuenta distingue tiempo restante del historial",delegate{var reading=AccountTime.Parse("<table><tr><td>Crédito:</td><td>250.5 CUP</td></tr><tr><th>Desde</th><th>Tiempo</th></tr><tr><td>2026/10/12</td><td>03:30:31</td></tr></table>");Assert(reading.Remaining==null&&reading.Credit==250.5m,"Confunde una conexión pasada con el tiempo restante");});
            Check("Tiempo explícito de cuenta se reconoce",delegate{var reading=AccountTime.Parse("<tr><td>Tiempo disponible:</td><td>125:09:30</td></tr>");Assert(reading.Remaining.HasValue&&reading.Remaining.Value.TotalHours>125,"No reconoce dato oficial");});
            Check("Consulta de tiempo no puede iniciar ni cerrar sesión",delegate{Assert(PortalClient.InformationEndpoint(new Uri(Origin,"/EtecsaQueryServlet"))&&!PortalClient.InformationEndpoint(new Uri(Origin,"/LoginServlet"))&&!PortalClient.InformationEndpoint(new Uri(Origin,"/LogoutServlet")),"La consulta permitiría cambiar una sesión");});
            Check("Captura de contador requiere sesión HTTPS confirmada",delegate{var form=PortalParser.Parse(LoginHtml("/LoginServlet"),Origin);var response=new PageResponse{Uri=new Uri(Origin,"/online.do"),Body="Usted está conectado <a>Cerrar sesión</a> ATTRIBUTE_UUID=12345678abcdef"};var session=NautaSession.Capture(form,response,"test@nauta.com.cu");Assert(session!=null&&session.ValidFor("test@nauta.com.cu")&&!session.ValidFor("otra@nauta.com.cu"),"Sesión no vinculada a su cuenta");response.Uri=new Uri("https://evil.test/online.do");Assert(NautaSession.Capture(form,response,"test@nauta.com.cu")==null,"Captura token de origen externo");});
            Check("Desactivar login cancela intento y conserva vigilancia",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaTests-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);var field=typeof(Engine).GetField("cycle",BindingFlags.NonPublic|BindingFlags.Instance);try{engine.Start();using(var token=new CancellationTokenSource()){field.SetValue(engine,token);engine.SetAutoLogin(false);Assert(token.IsCancellationRequested&&engine.Running&&!engine.Settings.AutoLoginEnabled&&!new SettingsStore(dir).Load().AutoLoginEnabled,"Apagar login no cancela o apaga la vigilancia");field.SetValue(engine,null);}}finally{field.SetValue(engine,null);engine.Shutdown();foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}});
            Check("Modo de barra y login sobreviven al reinicio",delegate{string dir=Path.Combine(Path.GetTempPath(),"AutoNautaTests-"+Guid.NewGuid().ToString("N"));try{var store=new SettingsStore(dir);store.Save(new AppSettings{IndicatorPinned=true,AutoLoginEnabled=false,ProtectedSession=SettingsStore.Protect("session-test-secret")});var settings=store.Load();Assert(settings.IndicatorPinned&&!settings.AutoLoginEnabled&&SettingsStore.Unprotect(settings.ProtectedSession)=="session-test-secret"&&!File.ReadAllText(store.ConfigPath).Contains("session-test-secret"),"No conserva preferencias o expone el token");}finally{foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}});
            Check("Sondas públicas HTTPS solo admiten lectura",delegate{var uri=new Uri("https://www.gstatic.com/generate_204");Assert(PinnedHttp.TrustedRequest(uri,null)&&!PinnedHttp.TrustedRequest(uri,"password=secret")&&!PinnedHttp.TrustedRequest(new Uri("https://www.gstatic.com/otra-ruta"),null)&&!PinnedHttp.TrustedRequest(new Uri("/relativo",UriKind.Relative),null),"Sonda permitiría enviar credenciales o cambiar de destino");});
            Check("Socket selecciona interfaz IPv4 con orden correcto",delegate{
                foreach(var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())if(nic.NetworkInterfaceType==System.Net.NetworkInformation.NetworkInterfaceType.Loopback){
                    int index=nic.GetIPProperties().GetIPv4Properties().Index;
                    using(var socket=new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork,System.Net.Sockets.SocketType.Stream,System.Net.Sockets.ProtocolType.Tcp)){
                        SocketPath.Select(socket,new NetworkLink{Index=index,LocalIp=System.Net.IPAddress.Loopback});
                        Assert((int)socket.GetSocketOption(System.Net.Sockets.SocketOptionLevel.IP,(System.Net.Sockets.SocketOptionName)31)==index,"La interfaz configurada en Windows no coincide");
                    }
                    return;
                }
                throw new Exception("No se encontró la interfaz de bucle local de Windows");
            });
            Check("Inicio sin elevación conserva controles de pausa",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"NautaTests-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);
                try{engine.Start();Assert(engine.Running&&engine.Current.Light!=Light.Red,"No inicia la vigilancia");engine.Pause();Assert(!engine.Running,"No detiene la vigilancia");}
                finally{engine.Shutdown();foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}
            });
            Check("Internet directo evita autenticar por fallo VPN",delegate{Assert(CaptiveProbe.Classify("HTTP/1.1 200 OK\r\nContent-Length: 22\r\n\r\nMicrosoft Connect Test")==CaptiveState.Internet,"No reconoce Internet existente");});
            Check("Redirección Nauta confirma necesidad de acceso",delegate{Assert(CaptiveProbe.Classify("HTTP/1.1 302 Found\r\nLocation: https://secure.etecsa.net:8443/\r\n\r\n")==CaptiveState.LoginRequired,"No reconoce petición de Nauta");});
            Check("Formulario aislado no confirma caída Nauta",delegate{Assert(CaptiveProbe.Classify("HTTP/1.1 200 OK\r\n\r\n"+LoginHtml("/LoginServlet"))==CaptiveState.Unknown,"Autenticaría ante un formulario ambiguo");});
            Check("No autentica ante redirección externa o ambigua",delegate{Assert(CaptiveProbe.Classify("HTTP/1.1 302 Found\r\nLocation: https://evil.test/\r\n\r\n")==CaptiveState.Unknown&&CaptiveProbe.Classify("HTTP/1.1 302 Found\r\nLocation: https://secure.etecsa.net:8443/\r\nLocation: https://evil.test/\r\n\r\n")==CaptiveState.Unknown,"Admite contexto no confirmado");});
            Check("HTTPS exacto y puerto correctos",delegate { Assert(PortalParser.Trusted(Origin),"No reconoce origen autorizado"); });
            Check("Rechaza HTTP y dominio parecido",delegate { Assert(!PortalParser.Trusted(new Uri("http://secure.etecsa.net:8443/")) && !PortalParser.Trusted(new Uri("https://secure.etecsa.net.evil.test:8443/")),"Origen inseguro aceptado"); });
            Check("Rechaza usuario embebido y otro puerto",delegate { Assert(!PortalParser.Trusted(new Uri("https://user@secure.etecsa.net:8443/")) && !PortalParser.Trusted(new Uri("https://secure.etecsa.net/")),"Origen incorrecto aceptado"); });
            Check("Formulario conserva CSRF y contexto",delegate { var p=PortalParser.Parse(LoginHtml("/LoginServlet"),Origin); Assert(p.Login && p.Action.AbsolutePath=="/LoginServlet" && p.Fields["CSRFHW"]=="a&b" && p.UserField=="username" && p.PasswordField=="password", "Formulario/contexto incorrectos"); });
            Check("Rechaza envío de credenciales a otro host",delegate { var p=PortalParser.Parse(LoginHtml("https://evil.test/LoginServlet"),Origin); Assert(!p.Login && p.Error.Length>0,"No bloquea destino externo"); });
            Check("Rechaza acción HTTP",delegate { var p=PortalParser.Parse(LoginHtml("http://secure.etecsa.net:8443/LoginServlet"),Origin); Assert(!p.Login && p.Error.Length>0,"No bloquea HTTP"); });
            Check("Rechaza formulario sin contexto Nauta",delegate { var p=PortalParser.Parse("<form method=post action=/LoginServlet><input name=username><input type=password name=password></form>",Origin); Assert(!p.Login && p.Error.Length>0,"Formulario desconocido admitido"); });
            Check("Comentarios y scripts no forman login",delegate { var p=PortalParser.Parse("<!--"+LoginHtml("/LoginServlet")+"--><script>var x=\""+LoginHtml("/LoginServlet")+"\";</script>",Origin); Assert(!p.Login,"Login falso detectado"); });
            Check("Sesión ya abierta no pide autenticar",delegate { var p=PortalParser.Parse("<div>Usted está conectado</div><a href=/LogoutServlet>Cerrar sesión</a>",Origin); Assert(p.Connected && !p.Login,"Sesión activa no reconocida"); });
            Check("Error de contraseña detiene intentos",delegate { var p=PortalParser.Parse("<script>alert(\"Usuario o contraseña incorrectos\");</script>",Origin); Assert(p.Fatal && p.Error.Length>0,"No identifica error permanente"); });
            Check("Saldo insuficiente detiene intentos",delegate { var p=PortalParser.Parse("<script>alert('Saldo insuficiente');</script>",Origin); Assert(p.Fatal,"No bloquea saldo insuficiente"); });
            Check("CAPTCHA necesita intervención",delegate { var p=PortalParser.Parse(LoginHtml("/LoginServlet")+"<img src=captcha.png>",Origin); Assert(!p.Login && p.Fatal,"CAPTCHA no bloqueado"); });
            Check("Codificación protege caracteres especiales",delegate { var f=new Dictionary<string,string>(); f["username"]="a+b@nauta.com.cu"; f["password"]="x&y=z"; string data=PortalParser.Encode(f); Assert(data.Contains("a%2Bb%40nauta.com.cu")&&data.Contains("x%26y%3Dz"),"Datos mal codificados"); });
            Check("Confirma múltiples fallos",delegate { var p=new RetryPolicy(); Assert(!p.ConfirmFailure()&&p.ConfirmFailure(),"Reintenta ante un único fallo"); });
            Check("Internet sano reinicia fallos",delegate { var p=new RetryPolicy(); p.ConfirmFailure(); p.ConfirmFailure(); p.Healthy(); Assert(p.Failures==0,"Fallos no reiniciados"); });
            Check("Espacia autenticaciones",delegate { var p=new RetryPolicy(); var now=DateTime.UtcNow; Assert(p.CanLogin(now),"Primer intento prohibido"); p.LastLogin=now; Assert(!p.CanLogin(now.AddSeconds(30))&&p.CanLogin(now.AddSeconds(91)),"Repite muy pronto"); });
            Check("Bloqueo de cuenta conserva estado",delegate { var p=new RetryPolicy(); p.AuthBlocked=true; p.Healthy(); Assert(p.AuthBlocked&&!p.CanLogin(DateTime.UtcNow),"Borra bloqueo de autenticación"); });
            Check("Espera creciente y limitada",delegate { var p=new RetryPolicy(); p.Failures=2; int first=p.DelaySeconds(15); p.Failures=30; Assert(first>=15&&p.DelaySeconds(15)<=120&&p.DelaySeconds(15)>first,"Espera incorrecta"); });
            Check("Formulario duplicado no se envía",delegate { string h=LoginHtml("/LoginServlet").Replace("</form>","<input type=hidden name=CSRFHW value=evil></form>"); Assert(!PortalParser.Parse(h,Origin).Login,"Admite parámetros ambiguos"); });
            Check("Contraseña cifrada recuperable y no literal",delegate { string encrypted=SettingsStore.Protect("test-no-real-secret-ñ&"); Assert(encrypted!="test-no-real-secret-ñ&" && SettingsStore.Unprotect(encrypted)=="test-no-real-secret-ñ&","Falla almacenamiento protegido"); });
            Check("Configuración conserva posición y secreto protegido",delegate { string dir=Path.Combine(Path.GetTempPath(),"NautaTests-"+Guid.NewGuid().ToString("N")); try { var store=new SettingsStore(dir); var c=new AppSettings { Username="test@nauta.com.cu", ProtectedPassword=SettingsStore.Protect("test-no-real-secret"), IndicatorX=42,IndicatorY=84 }; store.Save(c); var loaded=store.Load(); Assert(loaded.IndicatorX==42 && loaded.IndicatorY==84 && SettingsStore.Unprotect(loaded.ProtectedPassword)=="test-no-real-secret","Configuración incorrecta"); Assert(!File.ReadAllText(store.ConfigPath).Contains("test-no-real-secret"),"Contraseña en texto plano"); } finally { if(Directory.Exists(dir)) { foreach(string f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); } } });
            Check("Configuración dañada no se sobrescribe",delegate { string dir=Path.Combine(Path.GetTempPath(),"NautaTests-"+Guid.NewGuid().ToString("N")); try { var store=new SettingsStore(dir); File.WriteAllText(store.ConfigPath,"invalid"); bool blocked=false; try { store.Load(); } catch(InvalidDataException) { blocked=true; } Assert(blocked&&File.ReadAllText(store.ConfigPath)=="invalid","Sobrescribe configuración dañada"); } finally { if(Directory.Exists(dir)) { foreach(string f in Directory.GetFiles(dir)) File.Delete(f); Directory.Delete(dir); } } });
            Check("Tres fallos de autenticación frenan reintentos",delegate { var p=new RetryPolicy(); Assert(!p.AuthenticationFailed()&&!p.AuthenticationFailed()&&p.AuthenticationFailed()&&!p.CanLogin(DateTime.UtcNow),"Reintentos ilimitados"); });
            Check("Reconoce sesión en uso sin volver a autenticar",delegate { var p=PortalParser.Parse("<script>alert('La sesión se encuentra activa en otro equipo');</script>",Origin); Assert(p.SessionInUse&&!p.Login,"No reconoce sesión en uso"); });
            Check("HTTP 200 de portal no confirma Internet",delegate { Assert(!Connectivity.IsExpected(0,200,"<form>login</form>")&&!Connectivity.IsExpected(1,200,"<form>login</form>"),"Falso positivo de Internet"); });
            Check("Valida respuesta exacta de conexión",delegate { Assert(Connectivity.IsExpected(0,204,"")&&Connectivity.IsExpected(1,200,"Microsoft Connect Test"),"Respuesta legítima rechazada"); });
            Check("HTTP fragmentado conserva UTF8",delegate { byte[] data=Encoding.UTF8.GetBytes("3\r\nabc\r\n2\r\nñ\r\n0\r\n\r\n"); Assert(Encoding.UTF8.GetString(PinnedHttp.DecodeChunks(data))=="abcñ","Pierde caracteres en HTTP fragmentado"); });
            Check("Rechaza HTTP fragmentado incompleto",delegate { bool rejected=false; try{PinnedHttp.DecodeChunks(Encoding.ASCII.GetBytes("4\r\nabc"));}catch(IOException){rejected=true;}Assert(rejected,"Admite respuesta truncada"); });
            Check("Pausa impide publicar verde desde un ciclo cancelado",delegate {
                string dir=Path.Combine(Path.GetTempPath(),"NautaTests-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);
                FieldInfo worker=typeof(Engine).GetField("worker",BindingFlags.Instance|BindingFlags.NonPublic), cycle=typeof(Engine).GetField("cycle",BindingFlags.Instance|BindingFlags.NonPublic);
                try{using(var token=new CancellationTokenSource()){worker.SetValue(engine,Thread.CurrentThread);cycle.SetValue(engine,token);engine.Pause();
                    typeof(Engine).GetMethod("Set",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(engine,new object[]{Light.Green,"Internet conectado","Solicitud completada justo antes de pausar"});
                    Assert(engine.Current.Light==Light.Gray,"Ciclo cancelado cambió el indicador a verde");}}
                finally{worker.SetValue(engine,null);cycle.SetValue(engine,null);engine.Shutdown();foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}
            });
            Check("POST con respuesta perdida consume el límite",delegate { var p=new RetryPolicy(); for(int i=0;i<3;i++){try{p.LoginAttempt<int>(delegate{throw new IOException("Respuesta perdida");});}catch(IOException){}} Assert(p.AuthFailures==3&&p.AuthBlocked,"POST sin respuesta se reintentaría indefinidamente"); });
            Check("Cancelar una autenticación no consume el límite",delegate { var p=new RetryPolicy();try{p.LoginAttempt<int>(delegate{throw new OperationCanceledException();});}catch(OperationCanceledException){}Assert(p.AuthFailures==0,"Pausar consume intentos de cuenta"); });
            Check("Guardar cuenta cancela el intento anterior",delegate { string dir=Path.Combine(Path.GetTempPath(),"NautaTests-"+Guid.NewGuid().ToString("N"));var engine=new Engine(new SettingsStore(dir),true);FieldInfo cycle=typeof(Engine).GetField("cycle",BindingFlags.NonPublic|BindingFlags.Instance);var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(engine);try{using(var cancel=new CancellationTokenSource()){cycle.SetValue(engine,cancel);retry.AuthBlocked=true;engine.SaveAccount("test@nauta.com.cu","test-no-real-secret");Assert(cancel.IsCancellationRequested&&!retry.AuthBlocked&&retry.AuthFailures==0,"No cancela el ciclo antiguo ni desbloquea la cuenta nueva");}}finally{cycle.SetValue(engine,null);engine.Shutdown();foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);} });
            Check("Configuración ilegible se recupera de la copia de respaldo",delegate{
                foreach(string damage in new[]{"",new string('\0',200),"{\"Username\":"}){
                    string dir=Path.Combine(Path.GetTempPath(),"AutoNautaBackup-"+Guid.NewGuid().ToString("N"));try{
                        var store=new SettingsStore(dir);store.Save(new AppSettings{Username="test@nauta.com.cu",ProtectedPassword=SettingsStore.Protect("fake-password"),IndicatorX=42});
                        File.WriteAllText(store.ConfigPath,damage);
                        var reopened=new SettingsStore(dir);var loaded=reopened.Load();
                        Assert(reopened.RecoveredFromBackup&&loaded.IndicatorX==42&&SettingsStore.Unprotect(loaded.ProtectedPassword)=="fake-password","No recupera la configuración tras un guardado interrumpido");
                        reopened.Save(loaded);var repaired=new SettingsStore(dir);
                        Assert(repaired.Load().IndicatorX==42&&!repaired.RecoveredFromBackup,"No repara el archivo principal al volver a guardar");
                    }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
                }
            });
            Check("Eliminar credenciales también las quita de la copia de respaldo",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaBackup-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);var value=new AppSettings{Username="test@nauta.com.cu",ProtectedPassword=SettingsStore.Protect("fake-password")};store.Save(value);
                    Assert(File.ReadAllText(store.BackupPath).Contains("test@nauta.com.cu"),"Precondición: la copia refleja el guardado");
                    value.Username="";value.ProtectedPassword="";store.Save(value);
                    string backup=File.ReadAllText(store.BackupPath);
                    Assert(backup==File.ReadAllText(store.ConfigPath)&&!backup.Contains("test@nauta.com.cu"),"La copia conserva la cuenta eliminada");
                    File.WriteAllText(store.ConfigPath,"");
                    Assert(new SettingsStore(dir).Load().ProtectedPassword=="","Recuperar la copia devuelve una contraseña eliminada");
                }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Fallo al escribir la copia de respaldo no impide guardar y se reintenta",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaBackup-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);var value=new AppSettings{IndicatorX=1};store.Save(value);value.IndicatorX=2;
                    using(new FileStream(store.BackupPath,FileMode.Open,FileAccess.Read,FileShare.None))store.Save(value);
                    Assert(store.Load().IndicatorX==2,"Un fallo de la copia impide guardar la configuración");
                    store.Save(value);File.WriteAllText(store.ConfigPath,"");
                    Assert(new SettingsStore(dir).Load().IndicatorX==2,"No reintenta la copia de respaldo pendiente");
                }finally{foreach(string file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);}
            });
            Check("Plazos cuentan tiempo transcurrido, no la hora de Windows",delegate{
                long ticks=5000;var start=new DateTime(2026,1,1,12,0,0,DateTimeKind.Utc);var clock=new SteadyClock(start,()=>ticks,1000);
                var p=new RetryPolicy();p.LastLogin=clock.Now;ticks+=30000;
                Assert(clock.Now==start.AddSeconds(30)&&!p.CanLogin(clock.Now),"El plazo no avanza con el tiempo transcurrido");
                ticks+=61000;Assert(p.CanLogin(clock.Now),"Noventa segundos transcurridos no liberan el siguiente intento");
                DateTime before=SteadyClock.UtcNow;Thread.Sleep(30);DateTime after=SteadyClock.UtcNow;
                Assert(after>before&&Math.Abs((after-DateTime.UtcNow).TotalMinutes)<1,"El reloj compartido no avanza o parte de una hora incorrecta");
            });
            Check("El motor mide sus plazos con el reloj de tiempo transcurrido",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();Assert(test.Portal.Logins==1,"Precondición de login aceptado");
                    var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test.Engine);
                    var until=(DateTime)typeof(Engine).GetField("loginSucceededUntil",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test.Engine);
                    DateTime now=SteadyClock.UtcNow;
                    Assert(retry.LastLogin<=now&&(now-retry.LastLogin).TotalSeconds<30&&until>now.AddMinutes(2)&&until<=now.AddMinutes(3),"El login no fija sus plazos con el reloj compartido");
                    test.Cycle();Assert(test.Portal.Logins==1,"Repite el login dentro de la gracia");
                }
            });
            Check("Router prefiere adaptadores físicos a los virtuales de VPN",delegate{
                var ethernet=System.Net.NetworkInformation.NetworkInterfaceType.Ethernet;var wireless=System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211;
                int cable=Networks.RouterRank(ethernet,"Realtek PCIe GbE Family Controller"),wifi=Networks.RouterRank(wireless,"Intel(R) Wi-Fi 6 AX201 160MHz");
                Assert(cable<wifi,"El cable real deja de tener prioridad sobre el Wi-Fi");
                foreach(string adapter in new[]{"Famatech Radmin VPN Ethernet Adapter","LogMeIn Hamachi Virtual Ethernet Adapter","TAP-Windows Adapter V9","Hyper-V Virtual Ethernet Adapter"})
                    Assert(wifi<Networks.RouterRank(ethernet,adapter),"Un adaptador virtual gana al Wi-Fi real: "+adapter);
            });
            Check("Cierre de sesión envía el contexto de la sesión sin operación de contador",delegate{
                var session=NautaSession.ReadSavedPage(SavedOnline(),"test@nauta.com.cu");var fields=session.LogoutFields();
                Assert(fields["ATTRIBUTE_UUID"]=="12345678abcdef"&&fields["CSRFHW"]=="online-csrf"&&fields["username"]=="test@nauta.com.cu"&&fields["wlanuserip"]=="192.0.2.20"&&!fields.ContainsKey("op"),"Campos de cierre incorrectos");
                Assert(session.QueryFields()["op"]=="getLeftTime","El cierre alteró la consulta del contador");
            });
            Check("Solo una respuesta SUCCESS confirma el cierre",delegate{
                Assert(NautaSession.LogoutConfirmed(200,"logoutcallback('SUCCESS');")&&!NautaSession.LogoutConfirmed(200,"logoutcallback('FAILURE');")&&!NautaSession.LogoutConfirmed(302,"SUCCESS")&&!NautaSession.LogoutConfirmed(200,"")&&!NautaSession.LogoutConfirmed(200,"UNSUCCESSFUL"),"Confirma un cierre dudoso");
                Assert(PortalClient.LogoutEndpoint(new Uri(Origin,"/LogoutServlet"))&&!PortalClient.LogoutEndpoint(new Uri("https://evil.test/LogoutServlet"))&&!PortalClient.InformationEndpoint(new Uri(Origin,"/LogoutServlet")),"Destino de cierre no restringido");
            });
            Check("Cerrar sesión pausa, llama al portal y olvida la sesión",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();Assert(test.Portal.Logins==1&&test.Engine.Settings.ProtectedSession!="","Precondición: sesión capturada");
                    test.Engine.Logout();
                    Assert(test.Portal.Logouts==1&&test.Portal.LoggedOut.Uuid=="12345678abcdef","No envió el cierre con la sesión capturada");
                    Assert(!test.Engine.Running&&test.Engine.Settings.ProtectedSession==""&&test.Engine.Current.Message=="Sesión Nauta cerrada","No pausó o conservó la sesión cerrada");
                    test.Engine.Start();Assert(test.Engine.Running,"No permite reanudar tras cerrar");
                    test.Captive=CaptiveState.LoginRequired;test.Cycle();
                    Assert(test.Portal.Logins==2,"El cierre confirmado mantiene la espera del login anterior");
                }
            });
            Check("Cierre no confirmado conserva la sesión y queda en pausa",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();test.Portal.LogoutAnswer="logoutcallback('FAILURE');";test.Captive=CaptiveState.Internet;
                    bool refused=false;try{test.Engine.Logout();}catch(ArgumentException){refused=true;}
                    Assert(refused&&!test.Engine.Running&&test.Engine.Settings.ProtectedSession!=""&&test.Engine.Current.Light==Light.Red,"Da por cerrada una sesión que sigue abierta");
                }
            });
            Check("Sin datos de sesión no envía cierre y explica la situación",delegate{
                using(var test=new Scenario()){
                    test.Captive=CaptiveState.LoginRequired;test.Engine.Logout();
                    Assert(test.Portal.Logouts==0&&!test.Engine.Running&&test.Engine.Current.Message=="No había una sesión Nauta abierta","Router que pide acceso no se reconoce como sin sesión");
                    foreach(var state in new[]{CaptiveState.Internet,CaptiveState.Unknown}){test.Captive=state;bool refused=false;try{test.Engine.Logout();}catch(ArgumentException){refused=true;}
                    Assert(refused&&test.Portal.Logouts==0&&test.Engine.Current.Light==Light.Red,"Sesión sin datos se da por cerrada: "+state);}
                }
            });
            Check("Router que pide acceso a Nauta confirma la caída sin segunda espera",delegate{
                using(var test=new Scenario()){test.Captive=CaptiveState.LoginRequired;test.Cycle();Assert(test.Portal.Logins==1,"Espera una segunda comprobación aunque el router redirige al portal");}
                using(var test=new Scenario()){test.Captive=CaptiveState.Unknown;test.Cycle();Assert(test.Portal.Logins==0&&test.Engine.Current.Message=="Verificando caída","Un fallo dudoso inicia sesión sin confirmar");test.Cycle();Assert(test.Portal.Logins==1,"No inicia sesión tras confirmar");}
            });
            Check("Internet confirmado durante la consulta al router evita un login innecesario",delegate{
                using(var test=new Scenario()){
                    test.Internet=true;test.InternetDelayMs=Engine.EarlyRouterCheckMs+300;
                    test.OnCaptive=token=>{
                        token.WaitHandle.WaitOne(1500);
                        token.ThrowIfCancellationRequested();
                        return CaptiveState.LoginRequired;
                    };
                    test.Cycle();
                    Assert(test.Portal.Logins==0&&test.Engine.Current.Light==Light.Green,"Ignoró Internet ya confirmado por otra salida");
                }
            });
            Check("Sonda de Internet lenta: el router se consulta en paralelo",delegate{
                using(var test=new Scenario()){
                    test.InternetDelayMs=5000;test.Captive=CaptiveState.LoginRequired;var watch=System.Diagnostics.Stopwatch.StartNew();long loginAt=-1;
                    test.Portal.OnLogin=(form,user,password,token)=>{loginAt=watch.ElapsedMilliseconds;return new PageResponse{Code=200,Uri=new Uri(Origin,"/web/online.do?CSRFHW=online-csrf"),Body=OnlineHtml()};};
                    test.Cycle();
                    Assert(test.Portal.Logins==1&&loginAt>=0&&loginAt<3000,"Espera a que la sonda lenta agote su tiempo: login a los "+loginAt+" ms");
                }
                using(var test=new Scenario()){
                    test.InternetDelayMs=2500;test.Captive=CaptiveState.Unknown;test.Internet=true;test.Cycle();
                    Assert(test.Portal.Logins==0&&test.Engine.Current.Light==Light.Green,"Una respuesta dudosa del router descarta una sonda lenta que sí conecta");
                }
            });
            Check("Motivo de una respuesta dudosa del router queda en el registro sin datos de sesión",delegate{
                string detail;
                CaptiveProbe.Classify("HTTP/1.1 302 Found\r\nLocation: http://10.180.0.30:8080/login?CSRFHW=secreto&wlanuserip=192.0.2.1\r\n\r\n",out detail);
                Assert(detail.Contains("http://10.180.0.30:8080")&&!detail.Contains("secreto")&&!detail.Contains("wlanuserip"),"El motivo omite el destino o filtra parámetros: "+detail);
                CaptiveProbe.Classify("HTTP/1.1 200 OK\r\n\r\n<script>location='http://secure.etecsa.net/'</script>",out detail);
                Assert(detail.Contains("HTTP 200")&&detail.Contains("portal Nauta"),"No explica una página sin redirección: "+detail);
            });
            Check("Página del router que envía al portal Nauta confirma la caída; imitaciones no",delegate{
                foreach(string page in new[]{"<script>location='https://secure.etecsa.net:8443/'</script>","<meta http-equiv=refresh content=\"0;url=https://secure.etecsa.net:8443/?CSRFHW=x&amp;wlanuserip=192.0.2.1\">","<script>window.location.href=\"https://secure.etecsa.net:8443\";</script>"})
                    Assert(CaptiveProbe.Classify("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\n\r\n"+page)==CaptiveState.LoginRequired,"No reconoce la página del router: "+page);
                foreach(string page in new[]{"<script>location='http://secure.etecsa.net:8443/'</script>","<script>location='https://secure.etecsa.net:84430/'</script>","<script>location='https://secure.etecsa.net:8443@evil.test/'</script>","<script>location='https://secure.etecsa.net.evil.test:8443/'</script>","<a>secure.etecsa.net</a>",LoginHtml("/LoginServlet")})
                    Assert(CaptiveProbe.Classify("HTTP/1.1 200 OK\r\n\r\n"+page)==CaptiveState.Unknown,"Acepta una imitación del portal: "+page);
                Assert(CaptiveProbe.Classify("HTTP/1.1 404 Not Found\r\n\r\n<script>location='https://secure.etecsa.net:8443/'</script>")==CaptiveState.Unknown,"Acepta páginas de error");
            });
            Check("Sondas de Internet: una ruta muerta cuesta un tiempo límite, no dos",delegate{
                var link=new NetworkLink{Index=10};var watch=System.Diagnostics.Stopwatch.StartNew();int calls=0;
                var dead=Connectivity.CheckCurrent((host,token)=>new[]{IPAddress.Parse("198.51.100.6")},address=>link,(uri,address,l,token)=>{Interlocked.Increment(ref calls);token.WaitHandle.WaitOne(2000);throw new IOException("Tiempo agotado");},CancellationToken.None);
                long elapsed=watch.ElapsedMilliseconds;
                Assert(!dead.Connected&&calls==2&&elapsed<3800,"Las sondas se esperan una tras otra: "+elapsed+" ms");
                watch.Restart();calls=0;
                var slow=Connectivity.CheckCurrent((host,token)=>new[]{IPAddress.Parse("198.51.100.7")},address=>link,(uri,address,l,token)=>{Interlocked.Increment(ref calls);if(uri.Host=="www.gstatic.com"){token.WaitHandle.WaitOne(5000);throw new IOException("Sin respuesta");}return new PageResponse{Code=200,Body="Microsoft Connect Test"};},CancellationToken.None);
                Assert(slow.Connected&&watch.ElapsedMilliseconds<3000,"La segunda sonda no rescata a la primera bloqueada");
            });
            Check("Formulario de login no borra los datos de una sesión que sigue en uso",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();string saved=test.Engine.Settings.ProtectedSession;Assert(saved!="","Precondición: sesión capturada");
                    var until=typeof(Engine).GetField("loginSucceededUntil",BindingFlags.NonPublic|BindingFlags.Instance);until.SetValue(test.Engine,DateTime.MinValue);
                    var retry=(RetryPolicy)typeof(Engine).GetField("retry",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test.Engine);retry.LastLogin=DateTime.MinValue;
                    test.Portal.LoginAnswer="<script>alert('La sesión se encuentra activa en otro equipo');</script>";
                    test.Cycle();test.Cycle();
                    Assert(test.Portal.Logins==2&&test.Engine.Settings.ProtectedSession==saved,"Borra los datos de la sesión abierta al ver el formulario");
                    test.Engine.Logout();Assert(test.Portal.Logouts==1,"No puede cerrar la sesión que sigue en uso");
                }
            });
            Check("Preguntar antes de cerrar sesión está activado por defecto y se conserva",delegate{
                string dir=Path.Combine(Path.GetTempPath(),"AutoNautaConfirm-"+Guid.NewGuid().ToString("N"));try{
                    var store=new SettingsStore(dir);Directory.CreateDirectory(dir);File.WriteAllText(store.ConfigPath,"{\"Username\":\"test@nauta.com.cu\"}");
                    var loaded=store.Load();Assert(loaded.ConfirmLogout,"Una configuración anterior desactiva la confirmación");
                    loaded.ConfirmLogout=false;store.Save(loaded);Assert(!new SettingsStore(dir).Load().ConfirmLogout,"No recuerda «No volver a preguntar»");
                }finally{if(Directory.Exists(dir)){foreach(string f in Directory.GetFiles(dir))File.Delete(f);Directory.Delete(dir);}}
            });
            Check("Cierre programado se ejecuta una vez a su hora",delegate{
                using(var test=new Scenario()){
                    test.Cycle();test.Cycle();
                    DateTime target=DateTime.Now.AddHours(1);test.Engine.ScheduleLogout(target);
                    Assert(test.Engine.ScheduledLogout.HasValue&&Math.Abs((test.Engine.ScheduledLogout.Value-target).TotalSeconds)<1,"No guarda la hora local");
                    Assert(!test.Engine.RunScheduledLogout(DateTime.UtcNow,0)&&test.Portal.Logouts==0,"Cierra antes de tiempo");
                    Assert(test.Engine.RunScheduledLogout(DateTime.UtcNow.AddHours(2),0)&&test.Portal.Logouts==1&&!test.Engine.ScheduledLogout.HasValue&&!test.Engine.Running,"No cierra a la hora programada");
                    Assert(!test.Engine.RunScheduledLogout(DateTime.UtcNow.AddHours(3),0)&&test.Portal.Logouts==1,"Repite el cierre programado");
                    bool refused=false;try{test.Engine.ScheduleLogout(DateTime.Now.AddMinutes(-1));}catch(ArgumentException){refused=true;}
                    Assert(refused&&!test.Engine.ScheduledLogout.HasValue,"Admite una hora pasada");
                    test.Engine.ScheduleLogout(DateTime.Now.AddHours(1));test.Engine.ScheduleLogout(null);Assert(!test.Engine.ScheduledLogout.HasValue,"No cancela la programación");
                }
            });
            Check("Reanudar cancela los reintentos del cierre programado anterior",delegate{
                foreach(bool restart in new[]{false,true})using(var test=new Scenario()){
                    test.Cycle();test.Cycle();
                    test.Portal.LogoutAnswer="";
                    test.OnCaptive=token=>{
                        if(test.Portal.Logouts==1)throw new IOException("Red de prueba caída");
                        return CaptiveState.LoginRequired;
                    };
                    test.Engine.StatusChanged+=delegate{
                        if(restart&&test.Engine.Current.Message=="No se pudo cerrar la sesión")test.Engine.Start();
                    };
                    test.Engine.ScheduleLogout(DateTime.Now.AddHours(1));
                    bool closed=test.Engine.RunScheduledLogout(DateTime.UtcNow.AddHours(2),0);
                    if(restart)Assert(!closed&&test.Engine.Running&&test.Portal.Logouts==1&&test.Engine.Settings.ProtectedSession!="","Un reintento desconectó la sesión reanudada");
                    else Assert(closed&&!test.Engine.Running&&test.Portal.Logouts==2,"No reintentó el cierre tras un fallo de red");
                }
            });
            Check("Hora de cierre ya pasada hoy se programa para mañana",delegate{
                var now=new DateTime(2026,12,8,23,10,0);
                Assert(LogoutScheduleDialog.Next(now,0,30)==new DateTime(2026,12,9,0,30,0)&&LogoutScheduleDialog.Next(now,23,40)==new DateTime(2026,12,8,23,40,0)&&LogoutScheduleDialog.Next(now,23,10)==new DateTime(2026,12,9,23,10,0),"Calcula mal la próxima hora");
            });
            Console.WriteLine("RESULTADO: "+passed+" correctas, "+failed+" fallidas"); return failed==0?0:1;
        }
    }
    public static class TestEntry { public static int Main() { return CoreTests.Run(); } }
}