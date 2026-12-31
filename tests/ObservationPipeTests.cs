using System;
using System.Diagnostics;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ArcaneDesktop;

internal static class ObservationPipeTests
{
    const string Flag="--observation-pipe-child", Quoted="a b \"quoted\"\\";
    const string Marker="ARCANE_OBSERVATION_TEST_MARKER";
    const int Limit=1024*1024;
    static string Exe => typeof(ObservationPipeTests).Assembly.Location;
    static ObservationPipe Open(string signal="") =>
        new ObservationPipe(Exe,new[]{Flag,Quoted,"",signal});

    internal static int Child(string[] args)
    {
        if (args.Length==2 && args[1]=="descendant") { Thread.Sleep(20000); return 0; }
        if (args.Length<4 || args[1]!=Quoted || args[2]!="" || Environment.GetEnvironmentVariable(Marker)!=null)
            return 1;
        using (var signal=args[3]=="" ? null : EventWaitHandle.OpenExisting(args[3]))
        using (var input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true),false))
        using (var output=Console.OpenStandardOutput()) {
            void Write(string text) {
                var bytes=Encoding.UTF8.GetBytes(text);
                output.Write(bytes,0,bytes.Length);
                output.Flush();
            }
            while (true) {
                string line=input.ReadLine();
                switch (line) {
                    case null: signal?.Set(); return 0;
                    case "\"stderr\"":
                        Console.OpenStandardError().Write(new byte[131072],0,131072);
                        Write("{}\n");
                        break;
                    case "\"limit\"": Write("\""+new string('a',Limit-3)+"\"\n"); break;
                    case "\"overflow\"": Write(new string('a',Limit)); break; // No LF or EOF.
                    case "\"invalid\"": output.Write(new byte[]{0xFF,10},0,2); break;
                    case "\"extra\"": Write("{}\n{}\n"); break;
                    case "\"truncated\"": Write("{}"); return 0;
                    case "\"pid\"": Write(Process.GetCurrentProcess().Id+"\n"); break;
                    case "\"readonly\"":
                        var ro=Path.Combine(Environment.GetEnvironmentVariable("TEMP"),"locked.txt");
                        File.WriteAllText(ro,"x");
                        File.SetAttributes(ro,FileAttributes.ReadOnly);
                        Write(Environment.GetEnvironmentVariable("TEMP")+"\n");
                        break;
                    case "\"startup\"":
                    case "\"stall\"":
                        // Publish process IDs independently of stdout so the
                        // parent can interrupt a reply that has not completed.
                        using (var state=MemoryMappedFile.OpenExisting(args[3]+".state"))
                        using (var helper=Process.Start(new ProcessStartInfo(Exe,Flag+" descendant")
                            {UseShellExecute=false,CreateNoWindow=true})) {
                            var temp=Environment.GetEnvironmentVariable("TEMP");
                            if (temp!=Environment.GetEnvironmentVariable("TMP") ||
                                !Path.GetFileName(temp).StartsWith("Arcane-",StringComparison.Ordinal)) return 2;
                            var profile=Directory.CreateDirectory(Path.Combine(temp,"Profile","Default"));
                            File.WriteAllText(Path.Combine(profile.FullName,"state"),"fixture");
                            using (var writer=new BinaryWriter(state.CreateViewStream())) {
                                writer.Write(Process.GetCurrentProcess().Id);
                                writer.Write(helper.Id);
                                writer.Write(temp);
                            }
                            Write("{"); // Partial response, no LF.
                            signal.Set();
                            if (line=="\"startup\"") {
                                input.ReadLine();
                                signal.Set(); // EOF allowed startup to continue after Stop.
                            }
                            else Thread.Sleep(20000); // Require forced cleanup.
                        }
                        return 0;
                    case "\"fork\"":
                        using (var child=Process.Start(new ProcessStartInfo(Exe,Flag+" descendant")
                            {UseShellExecute=false,CreateNoWindow=true})) Write(child.Id+"\n");
                        signal.WaitOne(10000);
                        return 0;
                    default: Write(line+"\n"); break;
                }
            }
        }
    }

    static async Task Fails<T>(Task work) where T:Exception
    {
        try { await work; }
        catch (T) { return; }
        throw new Exception("Expected "+typeof(T).Name+" from the observation pipe.");
    }

    static async Task Reject<T>(string request) where T:Exception
    {
        var pipe=Open();
        try {
            await Fails<T>(pipe.ExchangeAsync(request,CancellationToken.None));
            await Fails<ObjectDisposedException>(pipe.ExchangeAsync("{}",CancellationToken.None));
        } finally { await pipe.CloseAsync(); }
    }

    static async Task Interrupt(bool startup,bool disconnect)
    {
        string name=@"Local\Arcane.Interrupt."+Guid.NewGuid().ToString("N");
        using (var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name))
        using (var state=MemoryMappedFile.CreateNew(name+".state",4096))
        using (var stop=new CancellationTokenSource()) {
            var args=new[]{Flag,Quoted,"",name,"--browser"};
            if (disconnect) args=new[]{Flag,Quoted,"",name,"--browser","--assist"};
            var pipe=new ObservationPipe(Exe,args);
            try {
                if (!startup) await pipe.ExchangeAsync("\"pid\"",stop.Token);
                var blocked=pipe.ExchangeAsync(startup ? "\"startup\"" : "\"stall\"",stop.Token);
                if (!await Task.Run(()=>signal.WaitOne(5000)) || blocked.IsCompleted)
                    throw new Exception("Observation did not pause mid-response.");
                using (var reader=new BinaryReader(state.CreateViewStream()))
                using (var child=Process.GetProcessById(reader.ReadInt32()))
                using (var helper=Process.GetProcessById(reader.ReadInt32())) {
                    string temp=reader.ReadString();
                    if (!File.Exists(Path.Combine(temp,"Profile","Default","state")))
                        throw new Exception("Missing fixture profile.");
                    await Fails<InvalidOperationException>(pipe.ExchangeAsync("{}",stop.Token));
                    if (disconnect) {
                        if (!string.Equals(child.MainModule.FileName,Exe,StringComparison.OrdinalIgnoreCase))
                            throw new Exception("Unexpected observation fixture process.");
                        child.Kill();
                        await Fails<IOException>(blocked);
                    } else {
                        stop.Cancel();
                        await Fails<OperationCanceledException>(blocked);
                    }
                    await pipe.CloseAsync();
                    if (!child.HasExited || !await Task.Run(()=>helper.WaitForExit(1500)) || Directory.Exists(temp))
                        throw new Exception("Interrupted observation left a process or browser profile.");
                    if (startup && signal.WaitOne(0)) throw new Exception("Cancelled browser startup continued.");
                    await Fails<ObjectDisposedException>(pipe.ExchangeAsync("{}",CancellationToken.None));
                }
            } finally { await pipe.CloseAsync(); }
        }
    }

    internal static async Task Run()
    {
        var token=CancellationToken.None;
        foreach (string invalid in new[]{"Smoke.exe",@"C:Smoke.exe",@"\\host\share\Smoke.exe",Path.ChangeExtension(Exe,"cmd")}) {
            try { new ObservationPipe(invalid,Array.Empty<string>()); }
            catch (ArgumentException) { continue; }
            throw new Exception("Accepted a nonlocal or relative observation runtime.");
        }
        var unopened=Open();
        await Fails<OperationCanceledException>(unopened.ExchangeAsync("{}",new CancellationToken(true)));
        await Fails<ObjectDisposedException>(unopened.ExchangeAsync("{}",token));
        const string sample="{\"name\":\"café ☃\"}";
        string max="\""+new string('é',2046)+"x\""; // 4096 bytes including LF.
        string name=@"Local\Arcane.Observation."+Guid.NewGuid().ToString("N");
        using (var signal=new EventWaitHandle(false,EventResetMode.AutoReset,name)) {
            string previous=Environment.GetEnvironmentVariable(Marker);
            Environment.SetEnvironmentVariable(Marker,"private");
            var pipe=Open(name);
            try {
                if (await pipe.ExchangeAsync(sample,token)!=sample ||
                    await pipe.ExchangeAsync("\"stderr\"",token)!="{}" ||
                    await pipe.ExchangeAsync(max,token)!=max ||
                    (await pipe.ExchangeAsync("\"limit\"",token)).Length!=Limit-1)
                    throw new Exception("Observation frame changed.");
            } finally {
                Environment.SetEnvironmentVariable(Marker,previous);
                await Task.WhenAll(pipe.CloseAsync(),pipe.CloseAsync());
            }
            if (!signal.WaitOne(0)) throw new Exception("Observation child did not see EOF.");

            pipe=Open(name);
            try {
                using (var descendant=Process.GetProcessById(int.Parse(await pipe.ExchangeAsync("\"fork\"",token)))) {
                    signal.Set(); // The idle runtime exits, leaving its descendant holding inherited pipes.
                    if (!await Task.Run(()=>descendant.WaitForExit(5000)))
                        throw new Exception("Observation descendant survived the runtime.");
                    await Fails<ObjectDisposedException>(pipe.ExchangeAsync("{}",token));
                }
            } finally { await pipe.CloseAsync(); }
        }
        await Interrupt(startup:true,disconnect:false);
        await Interrupt(startup:false,disconnect:false);
        await Interrupt(startup:false,disconnect:true);
        await Reject<InvalidDataException>(max+"x");
        await Reject<InvalidDataException>("{}\n{}");
        await Reject<InvalidDataException>("\"\uD800\"");
        await Reject<InvalidDataException>("\"overflow\"");
        await Reject<InvalidDataException>("\"invalid\"");
        await Reject<InvalidDataException>("\"extra\"");
        await Reject<IOException>("\"truncated\"");
        Console.WriteLine("PASS observation pipe framing, cancellation, EOF and process tree cleanup");
    }
}
