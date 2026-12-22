using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // null detects the request, "" sends chat only, an extension requests one file.
        string makeFormat;
        internal const string FixPage="page-repair", EditLines="line-edits";
        Turn repairBase;
        static bool Repair(string format) => format==FixPage || format==EditLines;
        bool longerFiles=true;
        bool PlainChat => !Options.Raw && !Options.Structured && Options.ToolText.Length==0;
        bool CanMake => PlainChat && pending.Count==0;

        static string FormatName(string ext) => ext==null ? "Make" : ext=="" ? "Chat only" :
            ext==FixPage ? "Web app fix" : ext==EditLines ? "Edit lines" :
            ext==".html" ? "Web app" : ext==".txt" ? "Document" : ext==".scad" ? "3D design" : Creations.ScriptLanguage(ext);

        internal void ChooseFormat(string format)
        {
            if (Busy) return;
            makeFormat=format;
            repairBase=Repair(format) ? History.LastOrDefault() : null;
            MarkProjectDraft();
            UpdateDestination();
            Prompt.Focus();
        }

        void MakeMenu()
        {
            if (Busy) return;
            var menu=new ContextMenu { PlacementTarget=Button("Make"),Placement=PlacementMode.Top };
            void Pick(ItemsControl parent,string format,string label)
            {
                var item=new MenuItem { Header=label, IsChecked=makeFormat==format,
                    IsEnabled=CanMake || string.IsNullOrEmpty(format) };
                item.Click+=(_,e)=>ChooseFormat(format);
                parent.Items.Add(item);
            }
            Pick(menu,null,"Auto");
            Pick(menu,"","Chat only");
            if (Repair(makeFormat) && repairBase!=null && repairBase==History.LastOrDefault()) {
                Pick(menu,FixPage,"Repair the complete page");
                if (makeFormat==EditLines || Creations.Source(repairBase.Text,".html")?.Length<=WebEdits.MaxPage)
                    Pick(menu,EditLines,"Edit individual lines");
            }
            menu.Items.Add(new Separator());
            Pick(menu,".html","Web page or app (.html)");
            Pick(menu,".txt","Document (.txt)");
            var scripts=new MenuItem { Header="Script",IsEnabled=CanMake };
            foreach (var ext in new[]{".py",".ps1",".js",".bat"})
                Pick(scripts,ext,FormatName(ext)+" ("+ext+")");
            menu.Items.Add(scripts);
            Pick(menu,".scad","3D design (.scad)");
            if (sessionLimit==Preferences.DefaultLimit) {
                menu.Items.Add(new Separator());
                var longer=new MenuItem { Header="Allow up to "+AutomaticFileLimit.ToString("N0")+" tokens for file replies",
                    ToolTip="The reply limit controls how much the model can write in one turn. Long chat history also needs room.",
                    IsCheckable=true,IsChecked=longerFiles };
                longer.Click+=(_,e)=>{longerFiles=longer.IsChecked;UpdateDestination();};
                menu.Items.Add(longer);
            }
            menu.IsOpen=true;
        }

        void RefreshMake()
        {
            var button=Button("Make");
            button.IsEnabled=!Busy && (CanMake || makeFormat!=null);
            button.Content=FormatName(makeFormat)+" ▾";
            button.ToolTip=CanMake ? "Choose a format for your next message" : "Use a plain chat without attachments to make a file.";
            AutomationProperties.SetName(button,"Make a file, "+(makeFormat==null ? "Auto" : FormatName(makeFormat)));
        }

        int FileContext => Caps.Context>0 ? Caps.Context : server==null ? settings.Context : 0;

        // Local workers and Arcane servers clamp to the space left after tokenization.
        // A proxy's upstream context does not tell us its own reply reserve.
        internal static int FileBudget(int context,bool knownWorker) =>
            knownWorker ? Math.Min(4096,context>0 ? context : 4096) :
            context>0 ? Math.Max(Preferences.DefaultLimit,Math.Min(2048,context/2)) : 2048;

        int AutomaticFileLimit => FileBudget(FileContext,server==null || (!server.UsesKeeper &&
            (server.OpenAI || (!server.Compatible && server.Arch!="compatible" && FileContext>0))));

        int FileLimit(string repair=null)
        {
            // A custom chat budget stays in force. The local worker also caps output
            // to the exact space left after tokenizing the prompt and history.
            if (!longerFiles || sessionLimit!=Preferences.DefaultLimit) return sessionLimit;
            return repair==EditLines ? Math.Min(1024,AutomaticFileLimit) : AutomaticFileLimit;
        }

        // Cache this on the answer while the prompt count is still for this request.
        // Later redraws can happen after another chat has used the same model.
        internal static int LargerFileLimit(int limit,int context,int prompt)
        {
            int next=Preferences.Limits.FirstOrDefault(n=>n>limit);
            if (context>0) next=Math.Min(next,context-Math.Max(1,prompt));
            return next>limit ? next : 0;
        }

        string FileDestination(string format)
        {
            if (server==null && model==null) return "Choose a model to create this";
            string file=FormatName(format)+"  ·  Up to "+FileLimit(format).ToString("N0")+" tokens";
            if (server!=null && workspace!=null) return "Review first · "+server.Address+" · "+file;
            return (server==null ? "" : "Sending to "+server.Address+"  ·  ")+file+"  ·  "+
                (server!=null || Creations.IsScript(format) || Repair(format) ? "Review before saving" : "Saves when complete");
        }

        void FinishFile(Turn reply)
        {
            var ext=reply.CreationFormat;
            if (string.IsNullOrWhiteSpace(Creations.Source(reply.Text,ext))) {
                reply.Notice=Creations.IsScript(ext) ? "Ask for one complete code block labeled "+FormatName(ext)+"." :
                    "The model didn’t return a complete file. Try a simpler request or another model.";
                return;
            }
            if (server==null && !Creations.IsScript(ext) && reply.RepairMode==null) SaveReply(reply,ext,false);
        }

        // A complete server draft can be repaired before its first save.
        static string UnsavedPage(Turn reply) =>
            reply.Role=="assistant" && reply.CreationFormat==".html" && reply.Creation==null &&
            reply.Calls.Count==0 && reply.Notice==null && reply.FileStatus==null ? Creations.Source(reply.Text,".html") : null;

        void OfferFile(StackPanel panel,Turn reply)
        {
            string ext=reply.CreationFormat;
            var actions=new WrapPanel {Margin=new Thickness(0,6,0,0)};
            if (reply.RepairMode!=null && reply.Creation==null && History.LastOrDefault()==reply)
                ReviewRepair(panel,actions,reply);
            if (reply.FileStatus!=null)
                panel.Children.Add(new TextBlock { Text=reply.FileStatus, TextWrapping=TextWrapping.Wrap, Foreground=Brush("Muted") });
            if (ext==null || reply.Creation!=null || reply.Notice!=null || reply.Calls.Count!=0 ||
                (server==null && workspace==null && !Creations.IsScript(ext) && reply.RepairMode==null) ||
                (workspace!=null && reply.FileStatus!=null)) {
                if (actions.Children.Count>0) panel.Children.Add(actions);
                return;
            }
            if (Creations.IsScript(ext))
                panel.Children.Add(new TextBlock { Text="Review the code before saving. Arcane won’t run it.",
                    TextWrapping=TextWrapping.Wrap, Foreground=Brush("Muted") });
            var save=ActionButton(reply.RepairMode!=null ? "Save revision" :
                "Save "+(Creations.IsScript(ext) ? FormatName(ext)+" script" : FormatName(ext).ToLowerInvariant())+
                " to Creations",()=>SaveReply(reply,ext,true));
            AutomationProperties.SetAutomationId(save,"SaveCreation");
            save.HorizontalAlignment=HorizontalAlignment.Left;
            save.FontWeight=FontWeights.SemiBold;
            actions.Children.Insert(0,save);
            if (History.LastOrDefault()==reply) OfferRepair(panel,actions,reply,UnsavedPage(reply));
            panel.Children.Add(actions);
        }

        static string ScriptHelp(string ext)
        {
            string command=ext==".py" ? "python" : ext==".ps1" ? "powershell -File" : ext==".bat" ? "cmd /c" : "node";
            return "Review the code in a text editor first. To run a trusted script, open a terminal in its folder and use "+
                command+" \"filename"+ext+"\" with the actual file name.";
        }
    }
}
