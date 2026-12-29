using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    // One accepted voice question. Capture -> decoder -> dispatcher -> TTS.
    // Keep only elapsed millisecond marks, never audio, prompts or identifiers.
    internal sealed class VoiceLatency
    {
        readonly Func<long> now;
        long pause=-1,endpoint=-1,recognized=-1,text=-1,phrase=-1,audio=-1;

        internal VoiceLatency(Func<long> clock=null)
        {
            if (clock==null) {
                var watch=Stopwatch.StartNew();
                clock=()=>watch.ElapsedMilliseconds;
            }
            now=clock;
        }

        internal void Endpoint(int silence) { pause=silence; endpoint=now(); }
        internal void Recognized() { recognized=now(); }
        internal void Text() { if (text<0) text=now(); }
        internal void Phrase() { if (phrase<0) phrase=now(); }
        internal void Audio(int bytes) { if (audio<0 && bytes>0) audio=now(); }

        internal long Total => pause>=0 && endpoint>=0 && recognized>=endpoint && text>=recognized &&
            phrase>=text && audio>=phrase ? pause+audio-endpoint : -1;
        internal string Detail => Total<0 ? null :
            "Pause detected in "+pause+" ms"+
            "\nFinish recognition   "+(recognized-endpoint)+" ms"+
            "\nFirst reply text   "+(text-recognized)+" ms"+
            "\nGather first phrase   "+(phrase-text)+" ms"+
            "\nFirst speech audio   "+(audio-phrase)+" ms"+
            "\nEstimated from the last voiced frame. Excludes speaker delay.";

        internal static void Show(TextBlock label,VoiceLatency turn)
        {
            bool ready=turn!=null && turn.Total>=0;
            label.Text=ready ? "Last reply · "+turn.Total.ToString("N0")+" ms to first audio" : "";
            label.ToolTip=turn?.Detail;
            AutomationProperties.SetHelpText(label,turn?.Detail ?? "");
            label.Visibility=ready ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
