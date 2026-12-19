using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace ArcaneDesktop
{
    // One directly launched runtime, one outstanding request. After any failure
    // the stream position is unknown and the session cannot be reused.
    internal sealed class ObservationPipe
    {
        const int RequestLimit=4096, ResponseLimit=1024*1024, DeadlineMs=10000;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        readonly object gate=new object();
        readonly ProcessStartInfo start;
        Task started,drain,closing;
        Task<string> pending;
        Process child;
        SafeFileHandle job;
        bool writing;
        internal event Action Disconnected;

        internal ObservationPipe(string executable,string[] arguments)
        {
            if (executable==null || !Regex.IsMatch(executable,@"^[A-Za-z]:[\\/]") ||
                !executable.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose an installed executable by its full local path.");
            if (arguments==null || arguments.Any(s=>s==null || s.IndexOfAny(new[]{'\0','\r','\n'})>=0))
                throw new ArgumentException("Invalid observation runtime arguments.");
            string path=Path.GetFullPath(executable);
            start=new ProcessStartInfo {
                FileName=path, WorkingDirectory=Path.GetDirectoryName(path),
                Arguments=string.Join(" ",arguments.Select(AppConnection.Quote)),
                UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true
            };
        }

        internal async Task<string> ExchangeAsync(string request,CancellationToken token)
        {
            // Framework's anonymous pipes use synchronous handles. Race the entire
            // operation against a deadline instead of relying on ReadAsync cancellation.
            using (var stop=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                Task<string> work;
                lock (gate) {
                    if (closing!=null) throw new ObjectDisposedException(nameof(ObservationPipe));
                    if (pending!=null) throw new InvalidOperationException("An observation is in progress.");
                    stop.CancelAfter(DeadlineMs);
                    var cancel=stop.Token;
                    pending=work=Task.Run(()=>Exchange(request,cancel));
                }
                try {
                    await Task.WhenAny(work,Task.Delay(Timeout.Infinite,stop.Token)).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (stop.IsCancellationRequested) throw new TimeoutException("Observation timed out.");
                    var reply=await work.ConfigureAwait(false);
                    lock (gate) {
                        CheckActive(token);
                        pending=null;
                    }
                    return reply;
                } catch {
                    await CloseAsync().ConfigureAwait(false);
                    throw;
                } finally { stop.Cancel(); }
            }
        }

        // Called under gate before each step that can start work or publish data.
        void CheckActive(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (closing!=null) throw new IOException("The observation runtime stopped.");
        }

        async Task<string> Exchange(string request,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(request) || request.Length>=RequestLimit ||
                request.IndexOfAny(new[]{'\r','\n','\0'})>=0 || request[0]=='\uFEFF')
                throw new InvalidDataException("Invalid observation request frame.");
            byte[] bytes;
            try { bytes=Utf8.GetBytes(request+"\n"); }
            catch (EncoderFallbackException) { throw new InvalidDataException("Invalid observation request text."); }
            if (bytes.Length>RequestLimit) throw new InvalidDataException("Observation request is too large.");
            lock (gate) {
                CheckActive(token);
                if (started==null) started=Task.Run(()=>Start(token));
            }
            await started.ConfigureAwait(false);
            lock (gate) {
                CheckActive(token);
                writing=true;
            }
            var input=child.StandardInput.BaseStream;
            input.Write(bytes,0,bytes.Length);
            input.Flush();
            lock (gate) writing=false;
            return Read(child.StandardOutput.BaseStream);
        }

        static string Read(Stream stream)
        {
            var frame=new byte[8192];
            int size=0;
            while (size<ResponseLimit) {
                if (size==frame.Length) Array.Resize(ref frame,2*size);
                int count=stream.Read(frame,size,frame.Length-size);
                if (count==0) throw new EndOfStreamException("Incomplete observation reply.");
                int end=Array.IndexOf(frame,(byte)'\n',size,count);
                size+=count;
                if (end<0) continue;
                if (end==0 || end!=size-1 || Array.IndexOf(frame,(byte)'\r',0,end)>=0 ||
                    Array.IndexOf(frame,(byte)0,0,end)>=0)
                    throw new InvalidDataException("Invalid observation reply frame.");
                string text;
                try { text=Utf8.GetString(frame,0,end); }
                catch (DecoderFallbackException) { throw new InvalidDataException("Invalid observation UTF-8."); }
                if (text[0]=='\uFEFF') throw new InvalidDataException("Unexpected observation preamble.");
                return text;
            }
            throw new InvalidDataException("Observation reply is too large.");
        }

        void Start(CancellationToken token)
        {
            if (new DriveInfo(start.FileName).DriveType==DriveType.Network || !File.Exists(start.FileName))
                throw new FileNotFoundException("Choose a local observation runtime.");
            // The pack supplies its own tools. Do not pass through provider keys,
            // interpreter options or search paths from Desktop's environment.
            start.EnvironmentVariables.Clear();
            foreach (var key in new[]{"SystemRoot","WINDIR","COMSPEC","USERPROFILE","USERNAME","USERDOMAIN",
                "HOMEDRIVE","HOMEPATH","TEMP","TMP","APPDATA","LOCALAPPDATA","PROGRAMDATA","PROGRAMFILES",
                "PROGRAMFILES(X86)","COMPUTERNAME","PROCESSOR_ARCHITECTURE","NUMBER_OF_PROCESSORS"}) {
                string value=Environment.GetEnvironmentVariable(key);
                if (value!=null) start.EnvironmentVariables[key]=value;
            }
            start.EnvironmentVariables["PATH"]=Environment.SystemDirectory+";"+Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // As in Worker, avoid the implicit BOM on redirected Framework stdin.
            if (Console.InputEncoding.CodePage==65001 && Console.InputEncoding.GetPreamble().Length!=0)
                Console.InputEncoding=new UTF8Encoding(false);
            job=CreateJobObject(IntPtr.Zero,null);
            var limits=new JobLimits {LimitFlags=KillOnJobClose};
            if (job.IsInvalid || !SetInformationJobObject(job,ExtendedLimitInformation,ref limits,Marshal.SizeOf(limits)))
                throw new Win32Exception();
            lock (gate) CheckActive(token);
            child=Process.Start(start);
            // The runtime must wait for the first request before starting its
            // driver or browser. Do not send anything unless containment succeeds.
            if (!AssignProcessToJobObject(job,child.SafeHandle)) throw new Win32Exception();
            var errors=child.StandardError.BaseStream;
            drain=Task.Run(()=>errors.CopyTo(Stream.Null,4096));
            child.Exited+=(sender,args)=>{
                _=CloseAsync();
                Disconnected?.Invoke();
            };
            child.EnableRaisingEvents=true;
        }

        internal Task CloseAsync()
        {
            lock (gate) {
                if (closing==null) {
                    // Never close/flush a writer concurrently with a blocked write.
                    bool abort=writing;
                    closing=ConfirmClose(Task.Run(()=>Shutdown(abort)));
                }
                return closing;
            }
        }

        // Process.Start can block in Windows image validation. Retire the pipe
        // immediately and keep cleanup alive even if the UI can no longer wait.
        static async Task ConfirmClose(Task cleanup)
        {
            if (await Task.WhenAny(cleanup,Task.Delay(3500)).ConfigureAwait(false)!=cleanup) {
                _=cleanup.ContinueWith(t=>{ _=t.Exception; },TaskContinuationOptions.OnlyOnFaulted);
                throw new IOException("Observer shutdown was not confirmed.");
            }
            await cleanup.ConfigureAwait(false);
        }

        async Task Shutdown(bool abort)
        {
            if (started==null) return;
            try { await started.ConfigureAwait(false); }
            catch (Exception) { abort=true; } // Start failures reach the caller through Exchange.
            try {
                if (!abort) {
                    child.StandardInput.Close();
                    child.WaitForExit(1500);
                }
            } catch (IOException) { }
            finally {
                job?.Dispose(); // Includes descendants even when the runtime exited first.
                if (child!=null) {
                    bool exited=false;
                    try {
                        if (!child.HasExited) child.Kill();
                    } catch (InvalidOperationException) { } catch (Win32Exception) { }
                    try { exited=child.WaitForExit(500); }
                    catch (InvalidOperationException) { } catch (Win32Exception) { }
                    try { Task.WaitAll(new Task[]{pending ?? Task.CompletedTask,drain ?? Task.CompletedTask},500); }
                    catch (AggregateException) { } // Broken pipes are expected when stopping.
                    try { child.StandardInput.Close(); } catch (IOException) { }
                    child.StandardOutput.Close();
                    child.StandardError.Close();
                    child.Dispose();
                    if (!exited) throw new IOException("Observer shutdown was not confirmed.");
                }
            }
        }

        const int ExtendedLimitInformation=9, KillOnJobClose=0x2000;

        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, including the six IO_COUNTERS.
        [StructLayout(LayoutKind.Sequential)]
        struct JobLimits
        {
            long processTime,jobTime;
            internal int LimitFlags;
            UIntPtr minWorkingSet,maxWorkingSet;
            int processLimit;
            UIntPtr affinity;
            int priority,scheduling;
            long reads,writes,other,readBytes,writeBytes,otherBytes;
            UIntPtr processMemory,jobMemory,peakProcessMemory,peakJobMemory;
        }

        [DllImport("kernel32.dll",SetLastError=true)]
        static extern SafeFileHandle CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool SetInformationJobObject(SafeFileHandle job,int info,ref JobLimits limits,int length);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool AssignProcessToJobObject(SafeFileHandle job,SafeProcessHandle process);
    }
}
