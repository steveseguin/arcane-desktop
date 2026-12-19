using ArcaneDesktop;
using System;
using System.Runtime.InteropServices;

internal static class ControlSpeakerTests
{
    sealed class Audio : Computer.IEndpointVolume
    {
        internal float Level;
        internal bool Muted,IgnoreWrite,FailWrite;
        internal int Opens,Reads,Writes,FailRead;
        internal Action FirstRead,SecondRead;

        internal string Run(string command) => Computer.Parse(command).RunSpeakers(Use);
        internal void Use(Action<Computer.IEndpointVolume> action)
        {
            Opens++;
            action(this);
        }
        void Read()
        {
            if (++Reads==FailRead) throw new COMException();
            if (Reads==1) FirstRead?.Invoke();
            if (Reads==2) SecondRead?.Invoke();
        }
        void Write()
        {
            Writes++;
            if (FailWrite) throw new COMException();
        }
        public void GetMute(out bool mute) { Read(); mute=Muted; }
        public void SetMute(bool mute,IntPtr context) { if (!IgnoreWrite) Muted=mute; Write(); }
        public void GetMasterVolumeLevelScalar(out float scalar) { Read(); scalar=Level; }
        public void SetMasterVolumeLevelScalar(float scalar,IntPtr context) { if (!IgnoreWrite) Level=scalar; Write(); }
        public void RegisterControlChangeNotify() => throw new NotSupportedException();
        public void UnregisterControlChangeNotify() => throw new NotSupportedException();
        public void GetChannelCount() => throw new NotSupportedException();
        public void SetMasterVolumeLevel() => throw new NotSupportedException();
        public void GetMasterVolumeLevel() => throw new NotSupportedException();
        public void SetChannelVolumeLevel() => throw new NotSupportedException();
        public void SetChannelVolumeLevelScalar() => throw new NotSupportedException();
        public void GetChannelVolumeLevel() => throw new NotSupportedException();
        public void GetChannelVolumeLevelScalar() => throw new NotSupportedException();
    }

    internal static void Run()
    {
        void Check(bool ok,string message) {
            if (!ok) throw new Exception("Speaker verification failed: "+message);
        }
        foreach (string command in new[]{"mute speakers","unmute","Set volume to 32%","volume 0","volume 100"}) {
            var audio=new Audio {Muted=command=="unmute",Level=0.003f};
            string first=audio.Run(command);
            Check(audio.Opens==1 && audio.Writes==1 && audio.Reads==2,"read, write and verify on one endpoint");
            var target=Computer.Parse(command);
            if (target.Mute.HasValue)
                Check(audio.Muted==target.Mute && audio.Level==0.003f && first==(audio.Muted ? "Speakers muted." : "Speakers unmuted."),
                    "mute leaves volume intact");
            else Check(audio.Level==target.Percent/100f && !audio.Muted && first=="Speaker volume set to "+target.Percent+"%.",
                "volume leaves mute intact");
            Check(audio.Run(command).Contains("already") && audio.Opens==2 && audio.Writes==1 && audio.Reads==4,
                "repeating a verified setting only reads");
        }
        foreach (string command in new[]{"mute","volume 45%"}) {
            using (var cancel=new System.Threading.CancellationTokenSource()) {
                var blocked=new Audio {FirstRead=cancel.Cancel};
                try {
                    Computer.Parse(command).RunSpeakers(blocked.Use,cancel.Token);
                    throw new Exception("Expected cancellation during first device read");
                } catch (OperationCanceledException) { }
                Check(blocked.Writes==0 && blocked.Reads==1,"cancel before speaker input");
            }
            foreach (var failed in new[]{new Audio {IgnoreWrite=true},new Audio {FailWrite=true},new Audio {FailRead=2}})
                Check(failed.Run(command).Contains("couldn't verify") && failed.Writes==1 && failed.Opens==1,
                    "no retry or success after disagreement or lost response");
            var unavailable=new Audio {FailRead=1};
            Check(unavailable.Run(command).Contains("no change") && unavailable.Writes==0,"no write without initial state");
        }
        var moved=new Audio {Level=0.30001f};
        moved.SecondRead=()=>moved.Level=0.6f;
        Check(moved.Run("volume 30%").Contains("no change") && moved.Writes==0 && moved.Reads==2,
            "recheck an apparently unchanged level");
        foreach (float invalid in new[]{float.NaN,float.PositiveInfinity,-0.1f,1.1f}) {
            var audio=new Audio {Level=invalid};
            Check(audio.Run("volume 20%").Contains("no change") && audio.Writes==0,"invalid volume");
        }
        var unused=new Audio();
        foreach (var action in new[]{Computer.Parse("volume up"),Computer.Parse("stop"),Computer.Parse("open example.org"),
            new Computer(),new Computer {Mute=true,Percent=80},new Computer {Percent=-1},new Computer {Percent=101}}) {
            try { action.RunSpeakers(unused.Use); }
            catch (InvalidOperationException) { continue; }
            throw new Exception("Speaker action accepted a nonabsolute request.");
        }
        Check(unused.Opens==0,"reject unsupported actions before opening a device");
        Console.WriteLine("PASS verified volume and mute changes, no-ops and uncertain outcomes on simulated speakers");
    }
}
