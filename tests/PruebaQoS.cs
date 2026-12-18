using System;
using System.IO;
using NautaReconnect;

class PruebaQoS {
    static int Main(){
        var log=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PruebaQoS.log");
        File.WriteAllText(log,"Prueba de QoS de salida\r\n");
        foreach(int code in new[]{46,-1,8}){
            var session=new NetworkQos();
            try{
                using(session){
                    var rule=new QosRule{Path=System.Windows.Forms.Application.ExecutablePath,Dscp=code,Kbps=code==8?0:512};
                    session.Start(new[]{rule});
                    File.AppendAllText(log,rule.Description+" OK\r\n");
                }
                File.AppendAllText(log,"Retirada "+session.Clean+"\r\n");
                if(!session.Clean)return 1;
            }catch(Exception e){File.AppendAllText(log,e.ToString()+"\r\nLimpieza "+session.Clean);return 1;}
        }
        return 0;
    }
}
