using ArcaneDesktop;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    // A real recognizer feeds the local routing predicates and a fixed mailbox.
    // Never send anything to an agent, open a microphone or switch a real project.
    static async Task ProjectVoiceReplay(string key)
    {
        var prefs=new Preferences(Path.GetFullPath(Path.Combine("build",Guid.NewGuid()+".txt")),@"Software\ArcaneNoInstallTest");
        var chat=new ChatWindow(prefs);
        try {
            if (!chat.speech.Cohere.TryGetValue(key,out var pack) && !chat.speech.Streaming.TryGetValue(key,out pack))
                throw new ArgumentException("Choose a Cohere or streaming microphone pack.");
            if (!pack.Ready) throw new InvalidOperationException("Install "+key+" in Speech first.");
            chat.ServicesPanel(true);
            ((TabControl)chat.Window.FindName("ServiceTabs")).SelectedIndex=1;
            ((CheckBox)chat.Window.FindName("Login")).IsEnabled=false;
            string option=key==Speech.Transcribe2 ? "CohereFull" : key==Speech.TranscribeNano ? "CohereNano" : "Live_"+key;
            ((ComboBoxItem)chat.Window.FindName(option)).IsSelected=true;
            ((Button)chat.Window.FindName("SaveServices")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            chat.ServicesPanel(false);
            await Task.Run(()=>pack.Run(Array.Empty<byte>(),_=>{},CancellationToken.None,"en"));
            var view=new CheckIn {
                Projects=new[]{new CheckIn.Project {Id="orchard",Name="Orchard"}},
                Remote=Json.Read(Json.Write(new {
                    connected=true,
                    pairs=new[]{
                        new {id="one",peer="desk",label="Studio",online=true},
                        new {id="two",peer="laptop",label="Travel",online=false}
                    },
                    jobs=new object[] {
                        new {pair="one",peer="desk",localProject="orchard",status="running"},
                        new {pair="one",peer="desk",localProject="orchard",status="failed",ended=true},
                        new {pair="one",peer="desk",incoming=true,status="review"},
                        new {pair="two",peer="laptop",localProject="orchard",status="waiting"}
                    }
                }))
            };
            bool Summary(string text,string yes,string no) {
                string answer=view.Answer(text,"This PC",true);
                return CheckIn.Aside(text) && answer.Contains("Studio") && !answer.Contains("This PC") &&
                    !answer.Contains("Travel") && answer.Contains(yes) && !answer.Contains(no);
            }
            bool Plain(string text) => !CheckIn.Aside(text) && !CheckIn.Quiet(text) && !CheckIn.End(text);
            var cases=new (string phrase,Func<string,bool> matches)[]{
                ("List computers.",CheckIn.ListComputers),
                ("What's running on Studio?",s=>Summary(s,"In progress","Failed")),
                ("What needs my attention on Studio?",s=>Summary(s,"Needs your review","In progress")),
                ("By the way, what's blocked on Orchard on Studio?",s=>Summary(s,"Failed","Needs your review") && !view.Answer(s,null).Contains("In progress")),
                ("Progress on Orchard on Studio.",s=>Summary(s,"In progress","Needs your review") && view.Answer(s,null).Contains("Failed")),
                ("Return to the previous project.",CheckIn.Previous),
                ("Switch to Orchard.",s=>CheckIn.Switch(s) && view.Find(s)?.Id=="orchard"),
                ("What is blocked on computer Studio?",s=>Summary(s,"Needs your review","In progress") && view.Answer(s,null).Contains("Failed")),
                ("Please list paired computers.",CheckIn.ListComputers),
                ("Switch back to the previous project.",CheckIn.Previous),
                ("Do not switch to Orchard.",Plain),
                ("Can you explain what's running on Studio?",Plain),
                ("Do not go back to the previous project.",Plain)
            };
            int correct=0,held=0;
            foreach (var item in cases) {
                Console.WriteLine("Expected "+item.phrase);
                try {
                    await ReplaySpeech(chat,key,item.phrase,"",true,false,scoreRoute:(text,cut)=>{
                        if (cut && item.matches(text)) correct++;
                        else Console.WriteLine("Route mismatch or no interruption for "+item.phrase);
                    });
                } catch (NoWords) {
                    held++;
                    Console.WriteLine("Repeat requested for "+item.phrase);
                }
            }
            Console.WriteLine(key+" correct="+correct+" held="+held+" other="+(cases.Length-correct-held));
            Check(correct==cases.Length,key+" matches project, progress and non-command speech");
        } finally { chat.Window.Close(); File.Delete(prefs.ServicePath); }
    }
}
