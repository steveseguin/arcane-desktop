using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        // A preview is opt-in. Only the disposable viewer sees the proposed
        // code. No connection back to Desktop or the saved project's storage.
        Button PreviewButton(string source,bool local=false)
        {
            var button=ActionButton(local ? "Preview fix" : "Preview and check",()=>{
                if (Busy) return;
                Attempt(()=>{
                    OpenReview(source,Launch);
                    Notice("Temporary browser preview opened. Check the results there before saving here.",true);
                });
            });
            button.ClearValue(Control.ForegroundProperty);
            button.Style=(Style)Window.Resources["Primary"];
            button.Padding=new Thickness(11,7,11,7);
            button.Margin=new Thickness(0,3,5,3);
            button.ToolTip="Run a temporary copy in your browser with sample data. Open only pages you trust.";
            AutomationProperties.SetAutomationId(button,local ? "CheckLocalFix" : "CheckCreation");
            return button;
        }

        internal void OpenReview(string source,Action<string> open)
        {
            var path=Path.Combine(Path.GetTempPath(),"Arcane-review-"+Guid.NewGuid().ToString("N")+".html");
            var timer=new DispatcherTimer { Interval=TimeSpan.FromMinutes(2) };
            int tries=0;
            void Remove(object sender,EventArgs e) {
                try { File.Delete(path); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                    if (++tries<3 && !closing) return;
                    Notice("Couldn’t remove the temporary preview at "+path);
                }
                timer.Stop();
                Window.Closed-=Remove;
            }
            using (var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.None)) {
                timer.Tick+=Remove;
                Window.Closed+=Remove;
                timer.Start();
                using (var writer=new StreamWriter(file,new UTF8Encoding(false)))
                    writer.Write(CreationPreview.Review(source));
            }
            try { open(path); }
            catch { Remove(null,EventArgs.Empty); throw; }
        }

        TextBox Changes(string text)
        {
            var box=Plain(text);
            box.FontSize=14;
            box.FontFamily=new System.Windows.Media.FontFamily("Consolas");
            box.Background=Brush("Pale");
            box.Padding=new Thickness(10,7,10,7);
            box.Margin=new Thickness(0,6,0,6);
            box.MaxHeight=190;
            box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            AutomationProperties.SetAutomationId(box,"CreationChanges");
            AutomationProperties.SetName(box,"Proposed changes. Minus is the original, plus is the replacement.");
            return box;
        }

        // A proposal can be refined before it is ever saved. Once the final
        // revision is kept, earlier drafts in that chain are ordinary answers
        // again and no longer need the extended saved chat format.
        void FinishReview(int index)
        {
            for (int i=index-2;i>=3;i-=2) {
                var draft=History[i];
                if (draft.RepairMode==null || draft.Creation!=null || draft.Notice!=null ||
                    History[i-1].RepairMode!=draft.RepairMode) break;
                History[i-1].RepairMode=draft.RepairMode=null;
            }
        }

        void LocalRepair(StackPanel panel,Turn turn,string source,string suggestion)
        {
            var changes=WebEdits.Diff(source,suggestion);
            if (string.IsNullOrEmpty(changes) || Creations.Source(suggestion,".html")!=suggestion) return;
            var body=new StackPanel { Margin=new Thickness(4,6,0,4) };
            body.Children.Add(Changes(changes));
            var buttons=new WrapPanel();
            buttons.Children.Add(PreviewButton(suggestion,true));
            var accept=ActionButton("Save fixed version",()=>{
                if (Busy || History.LastOrDefault()!=turn || Creations.Source(turn.Text,".html")!=source) return;
                if (Prompt.Text.Length!=0 || pending.Count>0) {
                    Notice("Send or clear your draft first.");
                    return;
                }
                Attempt(()=>{
                    bool fresh=turn.Creation==null && turn.FreshBrowserData;
                    var file=creations.SaveAnswer(Folder(History),suggestion,".html",null,out bool unchanged,fresh,
                        LastWebPage(History)?.Creation);
                    if (unchanged) { Notice("The latest file already has this fix.",true); return; }
                    History.Add(new Turn("user","Apply the reviewed local fix to the web page."));
                    History.Add(new Turn("assistant",suggestion){Creation=file,CreationFormat=".html",Building=true,
                        WebSources=turn.WebSources,FreshBrowserData=fresh});
                    FinishReview(History.Count-1);
                    Recents();
                    Redraw();
                    if (!SaveCurrentChat()) return;
                    Notice("Saved the local fix in Creations. The original is unchanged.",true);
                    Get<ScrollViewer>("Scroll").ScrollToEnd();
                });
            });
            AutomationProperties.SetAutomationId(accept,"SaveLocalFix");
            accept.FontWeight=FontWeights.SemiBold;
            buttons.Children.Add(accept);
            body.Children.Add(buttons);
            var expand=new Expander { Header="Review local fix · No model needed",Content=body,
                Foreground=Brush("Violet"), Margin=new Thickness(0,4,0,4) };
            AutomationProperties.SetAutomationId(expand,"LocalFix");
            panel.Children.Add(expand);
        }

        void ReviewRepair(StackPanel panel,WrapPanel actions,Turn answer)
        {
            if (History.Count<3) return;
            var page=History[History.Count-3];
            var question=History[History.Count-2];
            if (question.RepairMode!=answer.RepairMode) return;
            var original=Creations.Source(page.Text,".html");
            if (original==null) return;
            if (answer.Notice==null && answer.Calls.Count==0) {
                string changes=answer.RepairMode==EditLines ? WebEdits.Diff(original,answer.Text) : null;
                panel.Children.Add(new TextBlock { Text=changes!=null ? "Proposed line edits · Review before saving" :
                    "Proposed web page · Preview and check before saving",TextWrapping=TextWrapping.Wrap,
                    Foreground=Brush("Muted"),Margin=new Thickness(0,4,0,4) });
                if (!string.IsNullOrEmpty(changes)) panel.Children.Add(Changes(changes));
            }
            void Undo(bool full) {
                if (Busy || History.LastOrDefault()!=answer || History[History.Count-3]!=page) return;
                if (Prompt.Text.Length!=0 || pending.Count!=0 || (full && !CanMake)) {
                    Notice("Use a plain chat and send or clear your draft first.");
                    return;
                }
                History.RemoveRange(History.Count-2,2);
                Redraw();
                Recents();
                ChooseFormat(full ? FixPage : null);
                if (full) Draft(question.Text);
                if (!SaveCurrentChat()) return;
                Notice(full ? "Your request is ready for a full-page repair. Review it before sending." :
                    "Discarded the proposed fix. The original page is unchanged.",true);
            }
            var discard=ActionButton("Discard repair",()=>Undo(false));
            AutomationProperties.SetAutomationId(discard,"DiscardRepair");
            actions.Children.Add(discard);
            if (answer.RepairMode==EditLines) {
                var full=ActionButton("Try full page",()=>Undo(true));
                full.ToolTip="Discard this proposal and prepare the same request for a complete page";
                AutomationProperties.SetAutomationId(full,"FullPageRepair");
                actions.Children.Add(full);
            }
        }
    }
}
