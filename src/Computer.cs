using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace ArcaneDesktop
{
    // The composer owns media and URL actions. The inspector can call RunSpeakers
    // for an absolute speaker setting without gaining access to those actions.
    internal sealed class Computer
    {
        internal string Description, Address;
        internal int Media, Delta;
        internal int? Percent;
        internal bool? Mute;

        internal static Computer Parse(string text)
        {
            if (text.Length > 2048 || text.IndexOfAny(new[] {'\n','\r'}) >= 0) return null;
            string request = Regex.Replace(text.Trim(), @"^(?:please |(?:can|could) you (?:please )?)", "",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            var site = Regex.Match(request, @"^(?:open|visit|go to) (?:the browser (?:at|to) )?([^\s\\\x00-\x1f""<>]+)$",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (site.Success) {
                string input = site.Groups[1].Value;
                if (!input.Contains("://")) input = "https://" + input;
                if (!Uri.TryCreate(input,UriKind.Absolute,out var url) ||
                    (url.Scheme != "https" && url.Scheme != "http") || url.UserInfo != "" ||
                    (!url.IsLoopback && (url.HostNameType != UriHostNameType.Dns || !url.Host.Contains("."))) ||
                    !url.IsWellFormedOriginalString()) return null;
                return new Computer { Address=url.AbsoluteUri, Description="Open " + url.IdnHost + " in your browser" };
            }
            var command = request.ToLowerInvariant().TrimEnd('.','!','?');
            var volume = Regex.Match(command, @"^(?:set |turn )?(?:the |my )?(?:speaker |system )?volume (?:to )?(\d{1,3})(?:%| percent)?$");
            if (volume.Success && int.TryParse(volume.Groups[1].Value, out int level) && level <= 100)
                return new Computer { Percent=level, Description="Set speaker volume to " + level + "%" };
            if (Regex.IsMatch(command,@"^(?:un)?mute(?: (?:my |the )?(?:speakers|sound|audio|volume))?$")) {
                bool mute = command.StartsWith("mute",StringComparison.Ordinal);
                return new Computer { Mute=mute, Description=mute ? "Mute speakers" : "Unmute speakers" };
            }
            switch (command) {
                case "volume up": case "turn up the volume": case "turn it up":
                    return new Computer { Delta=5, Description="Raise speaker volume by 5%" };
                case "volume down": case "turn down the volume": case "turn it down":
                    return new Computer { Delta=-5, Description="Lower speaker volume by 5%" };
                case "next song": case "skip song": case "next track": case "skip this song":
                    return new Computer { Media=11, Description="Next track" };
                case "previous song": case "previous track":
                    return new Computer { Media=12, Description="Previous track" };
                case "stop": case "stop music": case "stop the music": case "stop playback":
                    return new Computer { Media=13, Description="Stop playback" };
                case "play": case "play music": case "play the music": case "resume music":
                    return new Computer { Media=46, Description="Play music" };
                case "pause": case "pause music": case "pause the music":
                    return new Computer { Media=47, Description="Pause music" };
            }
            return null;
        }

        internal string Run(Window window)
        {
            if (Address != null) {
                Process.Start(new ProcessStartInfo(Address) { UseShellExecute=true });
                return "Opened " + new Uri(Address).IdnHost + " in your browser.";
            }
            if (Media != 0) {
                var handle = new WindowInteropHelper(window).Handle;
                // WM_APPCOMMAND routes to the active media player, like a media key.
                if (SendMessageTimeout(handle,0x319,handle,(IntPtr)(Media << 16),2,1500,out var result) == IntPtr.Zero)
                    throw new InvalidOperationException("Windows did not respond to the media control.");
                return "Sent “" + Description + "” to Windows. Your player must support media controls.";
            }
            if (Delta==0) return RunSpeakers();
            string feedback=null;
            WithSpeakers(audio => {
                audio.GetMasterVolumeLevelScalar(out float previous);
                int value=Math.Max(0,Math.Min(100,(int)Math.Round(previous*100)+Delta));
                audio.SetMasterVolumeLevelScalar(value/100f,IntPtr.Zero);
                feedback="Speaker volume set to "+value+"%.";
            });
            return feedback;
        }

        internal string RunSpeakers(CancellationToken token=default(CancellationToken)) => RunSpeakers(WithSpeakers,token);

        internal string RunSpeakers(Action<Action<IEndpointVolume>> withSpeakers,CancellationToken token=default(CancellationToken))
        {
            if (Address!=null || Media!=0 || Delta!=0 || Mute.HasValue==Percent.HasValue || Percent<0 || Percent>100)
                throw new InvalidOperationException("Request mute, unmute or an exact speaker volume.");

            bool attempted=false,verified=false;
            try {
                // Acquire once so a change of default device cannot redirect the write or readback.
                token.ThrowIfCancellationRequested();
                withSpeakers(audio=>{
                    if (Mute.HasValue) {
                        audio.GetMute(out bool before);
                        token.ThrowIfCancellationRequested();
                        if (before!=Mute.Value) {
                            attempted=true;
                            audio.SetMute(Mute.Value,IntPtr.Zero);
                        }
                        token.ThrowIfCancellationRequested();
                        audio.GetMute(out bool after);
                        verified=after==Mute.Value;
                    } else {
                        if (!AtVolume(audio,Percent.Value)) {
                            token.ThrowIfCancellationRequested();
                            attempted=true;
                            audio.SetMasterVolumeLevelScalar(Percent.Value/100f,IntPtr.Zero);
                        }
                        token.ThrowIfCancellationRequested();
                        verified=AtVolume(audio,Percent.Value);
                    }
                });
            } catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception) {
                // The setter itself can fail after applying the change. Never replay it.
                verified=false;
            }
            if (!verified) return attempted ?
                "I couldn't verify the speaker change. Check your Windows sound settings." :
                "I couldn't confirm the speaker setting. I made no change.";
            if (Mute.HasValue) return (attempted ? "Speakers " : "Speakers were already ")+(Mute.Value ? "muted." : "unmuted.");
            return (attempted ? "Speaker volume set to " : "Speaker volume was already ")+Percent.Value+"%.";
        }

        static bool AtVolume(IEndpointVolume audio,int percent)
        {
            audio.GetMasterVolumeLevelScalar(out float level);
            if (!(level>=0 && level<=1)) throw new InvalidOperationException("Invalid speaker volume.");
            // Compare whole percentages without rounding a nonzero output down to silence.
            return percent==0 || percent==100 ? level==percent/100f :
                Math.Round(level*100f,MidpointRounding.AwayFromZero)==percent;
        }

        // Read the Windows multimedia defaults for the local speaker check.
        // This path never opens a capture stream or changes an endpoint.
        internal static string SoundDevice(bool input)
        {
            IDevices devices=null;
            IDevice device=null;
            IProperties properties=null;
            try {
                devices=(IDevices)new Devices();
                devices.GetDefaultAudioEndpoint(input ? 1 : 0,1,out device);
                device.OpenPropertyStore(0,out properties);
                var key=new PropertyKey {Id=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Index=14};
                properties.GetValue(ref key,out var value);
                try {
                    if (value.Type==31 && value.Text!=IntPtr.Zero) {
                        var name=Marshal.PtrToStringUni(value.Text);
                        if (!string.IsNullOrWhiteSpace(name)) return name;
                    }
                } finally { PropVariantClear(ref value); }
            } catch (COMException) { }
            finally {
                if (properties!=null) Marshal.ReleaseComObject(properties);
                if (device!=null) Marshal.ReleaseComObject(device);
                if (devices!=null) Marshal.ReleaseComObject(devices);
            }
            return input ? "Default Windows input" : "Default Windows output";
        }

        [StructLayout(LayoutKind.Sequential,Pack=4)]
        struct PropertyKey { internal Guid Id; internal uint Index; }
        [StructLayout(LayoutKind.Explicit,Size=24)]
        struct PropertyValue {
            [FieldOffset(0)] internal ushort Type;
            [FieldOffset(8)] internal IntPtr Text;
        }
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropertyValue value);
        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IProperties {
            void GetCount();
            void GetAt();
            void GetValue(ref PropertyKey key,out PropertyValue value);
        }

        internal static void WithSpeakers(Action<IEndpointVolume> action)
        {
            var devices = (IDevices)new Devices();
            IDevice device = null;
            IEndpointVolume audio = null;
            try {
                devices.GetDefaultAudioEndpoint(0,1,out device);
                var id = typeof(IEndpointVolume).GUID;
                device.Activate(ref id,23,IntPtr.Zero,out audio);
                action(audio);
            } catch (COMException ex) when (ex.ErrorCode == unchecked((int)0x80070490)) {
                throw new InvalidOperationException("Windows couldn't find an audio output. Connect headphones or select a speaker in Sound settings.");
            } finally {
                if (audio != null) Marshal.ReleaseComObject(audio);
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(devices);
            }
        }

        [DllImport("user32.dll")]
        static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr w,IntPtr l,uint flags,uint wait,out IntPtr result);
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class Devices {}
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices {
            void EnumAudioEndpoints();
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid id,int context,IntPtr args,out IEndpointVolume instance);
            void OpenPropertyStore(uint mode,out IProperties properties);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IEndpointVolume {
            void RegisterControlChangeNotify();
            void UnregisterControlChangeNotify();
            void GetChannelCount();
            void SetMasterVolumeLevel();
            void SetMasterVolumeLevelScalar(float scalar,IntPtr context);
            void GetMasterVolumeLevel();
            void GetMasterVolumeLevelScalar(out float scalar);
            void SetChannelVolumeLevel();
            void SetChannelVolumeLevelScalar();
            void GetChannelVolumeLevel();
            void GetChannelVolumeLevelScalar();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute,IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }
    }
}
