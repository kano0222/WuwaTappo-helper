using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Tappo {
    internal static class PetLifecycleChecks {
        static int checks;
        static void Check(bool pass,string message) {checks++;if(!pass)throw new Exception(message);}
        // A real isolated process and TCP listener, with no game, account or CDP mutations.
        public static int Fixture(string root) {
            var listener=new TcpListener(IPAddress.Loopback,Instances.DebugPort(Environment.CommandLine));listener.Start();
            try {
                File.WriteAllText(Path.Combine(root,"ready"),"ready");
                var until=DateTime.UtcNow.AddSeconds(30);
                while(!File.Exists(Path.Combine(root,"quit"))&&DateTime.UtcNow<until)Thread.Sleep(20);
                return File.Exists(Path.Combine(root,"quit"))?0:3;
            } finally {listener.Stop();}
        }
        static Process Start(FixtureProcesses children,string root) {
            Directory.CreateDirectory(root);
            var app=Path.Combine(root,"WuwaTappo.exe");
            if(!File.Exists(app))File.Copy(Platform.Executable,app);
            File.Delete(Path.Combine(root,"quit"));File.Delete(Path.Combine(root,"ready"));
            var child=children.Start(new ProcessStartInfo(app,"--pet-fixture \""+root+"\" --remote-debugging-port="+Instances.AvailablePort()) {UseShellExecute=false,CreateNoWindow=true});
            var until=DateTime.UtcNow.AddSeconds(8);
            while(!child.HasExited&&!File.Exists(Path.Combine(root,"ready"))&&DateTime.UtcNow<until)Thread.Sleep(20);
            Check(!child.HasExited&&File.Exists(Path.Combine(root,"ready")),"pet fixture did not start");return child;
        }
        static int Probe(FixtureProcesses children,string app) {
            var child=children.Start(new ProcessStartInfo(Platform.Executable,"--instance-lease-check \""+app+"\"") {UseShellExecute=false,CreateNoWindow=true});
            if(!child.WaitForExit(8000))throw new Exception("lease probe timed out");
            return child.ExitCode;
        }
        public static int Run() {
            checks=0;
            var root=Path.Combine(Path.GetTempPath(),"tappo-pet-lifecycle-"+Guid.NewGuid().ToString("N"));
            var one=Path.Combine(root,"one");var two=Path.Combine(root,"two");
            var app=Path.Combine(one,"WuwaTappo.exe");var other=Path.Combine(two,"WuwaTappo.exe");
            var children=new FixtureProcesses(root);
            bool passed=false;
            try {
                var first=Start(children,one);var second=Start(children,two);
                bool unknownLiveRejected=false;
                try {Platform.MatchRunningProcesses(app,new[]{first},pid=>null);}
                catch(ConnectionFailureException error) {unknownLiveRejected=error.Kind=="app-mismatch";}
                Check(unknownLiveRejected,"unreadable live process bypassed ownership check");
                var client=new FakeClient {QuitResult=()=>{File.WriteAllText(Path.Combine(one,"quit"),"quit");return Task.FromResult(0);}};
                using(Instances.Acquire(other)) {
                    using(Instances.Acquire(app)) {
                        Check(Probe(children,app)==2,"running lease not held");
                        Platform.ClosePet(client,app).GetAwaiter().GetResult();
                        Check(first.WaitForExit(3000)&&first.ExitCode==0&&!Platform.CheckRunningApp(app),"selected pet not closed");
                        Check(!Platform.MatchRunningProcesses(app,new[]{first},pid=>null),"process exiting after enumeration was treated as an unknown live pet");
                        Check(Platform.MatchRunningProcesses(other,new[]{first,second},pid=>pid==second.Id?other:null),"exited process prevented identifying the remaining live pet");
                        Check(!second.HasExited&&Platform.CheckRunningApp(other),"closing selected pet affected another pet");
                    }
                    Check(Probe(children,app)==0&&Probe(children,other)==2,"stop did not release only selected lease");
                    var restarted=Start(children,one);
                    Check(Platform.CheckRunningApp(app),"pet could not restart after close");
                    Platform.ClosePet(client,app).GetAwaiter().GetResult();
                    Check(restarted.WaitForExit(3000)&&restarted.ExitCode==0&&client.Quits==2,"restarted pet did not close cleanly");
                }
                passed=true;
                return checks;
            } finally {children.Finish(passed,one,two);}
        }
    }
}
