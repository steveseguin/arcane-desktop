using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        ProjectStore projectStore;
        NamedProject workspace;
        // Session-only. A replacement with the same display name cannot
        // receive a return to the previous project.
        string previousProject;
        readonly DispatcherTimer draftSave=new DispatcherTimer {Interval=TimeSpan.FromSeconds(1.5)};
        bool projectDirty;
        internal NamedProject ActiveProject => workspace;

        void InitializeWorkspaces()
        {
            projectStore=new ProjectStore(settings);
            ReviewProject=ReviewProjectDialog;
            Button("Workspaces").Click+=(_,e)=>OpenWorkspaces();
            Button("CurrentWorkspace").Click+=(_,e)=>WorkspaceDetails();
            Button("LeaveWorkspace").Click+=(_,e)=>SelectChat(new List<Turn>());
            Button("WorkWithText").Click+=(_,e)=>OpenQuickAssist();
            Button("TaskGuide").Click+=(_,e)=>OpenTaskGuide();
            Button("AddDocuments").Click+=(_,e)=>ChooseDocuments(false);
            draftSave.Tick+=(_,e)=>{ draftSave.Stop(); if (!Busy && projectDirty) SaveWorkspace(); };
            Prompt.TextChanged+=(_,e)=>MarkProjectDraft();
        }

        void MarkProjectDraft()
        {
            if (workspace==null || Busy) return;
            projectDirty=true;
            draftSave.Stop();
            draftSave.Start();
        }

        void RefreshWorkspace()
        {
            bool active=workspace!=null;
            Get<DockPanel>("WorkspaceStrip").Visibility=active ? Visibility.Visible : Visibility.Collapsed;
            Button("Workspaces").Foreground=Brush(active ? "Violet" : "Ink");
            foreach (var id in new[]{"Workspaces","LeaveWorkspace","CurrentWorkspace","AddDocuments","WorkWithText","TaskGuide"})
                Button(id).IsEnabled=!Busy;
            if (!active) return;
            int count=workspace.Sources.Count(s=>s.Selected);
            string summary=workspace.Name+"  ·  "+count+(count==1 ? " source" : " sources")+" selected";
            Label("WorkspaceTitle").Text=summary;
            Button("CurrentWorkspace").ToolTip="Project sources, instructions and paired work";
        }

        internal bool SaveWorkspace()
        {
            draftSave.Stop();
            if (workspace==null) return true;
            try {
                workspace.Capture(History,Prompt.Text,makeFormat);
                projectStore.Save(workspace);
                projectDirty=false;
                return true;
            } catch (Exception ex) {
                projectDirty=true;
                Notice("Project changes are unsaved. "+ex.Message+" Open Projects for recovery options.");
                return false;
            }
        }

        bool SaveCurrentChat() => workspace!=null ? SaveWorkspace() :
            server!=null || !saved.Enabled || StoreHistory(localChats);

        internal string CreateWorkspace(string name,bool keep=false)
        {
            if (Busy || (keep && pending.Count!=0))
                throw new InvalidOperationException("Finish the request and remove any pending media before keeping a text project.");
            if (projectDirty && !SaveWorkspace()) throw new IOException("Could not save the open project.");
            var item=new NamedProject {Name=name.Trim()};
            if (keep) item.Capture(History,Prompt.Text,makeFormat);
            projectStore.Save(item);
            ActivateWorkspace(item);
            return item.Id;
        }

        internal void OpenWorkspace(string id,string expectedName=null)
        {
            if (Busy) return;
            if (workspace?.Id==id) { ShowLibrary(false); return; }
            if (projectDirty && !SaveWorkspace()) return;
            var target=projectStore.Load(id);
            if (expectedName!=null && target.Name!=expectedName) return;
            ActivateWorkspace(target);
        }

        void ActivateWorkspace(NamedProject item)
        {
            if (workspace==null) ParkDraft();
            StopQuestions();
            previousProject=workspace?.Id;
            workspace=item;
            var chat=item.Restore();
            drafts[chat]=new ChatDraft {Text=item.Draft,Start=item.Draft.Length,Format=item.Format,
                RepairBase=Repair(item.Format) ? chat.LastOrDefault() : null,Files=Array.Empty<Attachment>()};
            RestoreChat(chat);
            draftSave.Stop();
            projectDirty=false;
            Notice("Project open. Text and drafts stay on this PC. "+(server!=null ? "Review before sending to "+server.Address+"." :
                model==null ? "Choose a local model or connect to a server." : "Using your local model."),true);
        }

        internal string ProjectName(string id)
        {
            try { return projectStore.Load(id).Name; }
            catch (Exception) { return null; }
        }

        internal string ImportProjectResult(string projectId,string jobId,string prompt,string result)
        {
            if (string.IsNullOrWhiteSpace(jobId) || string.IsNullOrWhiteSpace(result))
                throw new ArgumentException("No completed reply to import.");
            var target=workspace?.Id==projectId ? workspace : projectStore.Load(projectId);
            if (target.Receipts.Contains(jobId)) return "This reply is already in "+target.Name+".";
            var source=new NamedProject.Source {Name="Paired reply "+(target.Receipts.Count+1),
                Text="Task\n"+prompt+"\n\nReply\n"+result};
            target.Receipts.Add(jobId);
            target.Sources.Add(source);
            try { projectStore.Save(target); }
            catch {
                target.Sources.Remove(source);
                target.Receipts.Remove(jobId);
                throw;
            }
            return "Added the reply to "+target.Name+". Review it under Project sources.";
        }

        internal sealed class ProjectRequestReview
        {
            internal string Destination,Instructions,Material,Summary,Request,Previous;
            internal bool IncludePrevious=true,AllowOmit;
            internal string WebSources;
            internal bool OfferFreshData,FreshBrowserData;
            internal string FocusLabel,FocusKey;
            internal bool CanFind => snapshots!=null;
            NamedProject.Source[] snapshots;
            int maxFocus;
            string broad,broadSummary,focused,focusedSummary;

            internal void OfferFocus(IEnumerable<NamedProject.Source> sources,int budget)
            {
                if (string.IsNullOrEmpty(Material)) return;
                snapshots=sources.Where(s=>s.Selected).ToArray();
                broad=Material;
                broadSummary=Summary;
                maxFocus=budget;
                if (Material.Length<2000) return;
                string found=ProjectExcerpts.Focus(snapshots,Request,Math.Min(2400,Math.Min(budget,Material.Length/2)),
                    out string summary,out string key);
                if (found!=null) SetFocus(key,found,summary);
            }

            internal bool Find(string phrase,out string problem)
            {
                string found=ProjectExcerpts.FocusOn(snapshots,phrase,maxFocus,out string summary,out problem);
                if (found==null) return false;
                SetFocus(phrase.Trim(),found,summary);
                return true;
            }

            void SetFocus(string key,string text,string summary)
            {
                focused=text;
                focusedSummary=summary;
                FocusKey=key;
                FocusLabel="Focus on “"+key+"”  ·  "+focused.Length.ToString("N0")+" characters (broader preview "+broad.Length.ToString("N0")+")";
                ChooseFocus(true);
            }

            internal void ChooseFocus(bool useFocus)
            {
                Material=useFocus ? focused : broad;
                Summary=useFocus ? focusedSummary : broadSummary;
            }
        }
        internal Func<ProjectRequestReview,bool> ReviewProject;

        ProjectRequestReview PrepareProject(string prompt,Turn retry,string repairMode,bool webPage,bool lookup)
        {
            bool editLines=repairMode==EditLines;
            var view=new ProjectRequestReview {
                Request=prompt, Instructions=workspace.Instructions,
                Destination=server!=null ? server.Model+" · "+server.Address : Path.GetFileName(model)+" · This PC"
            };
            var past=History.Take(History.Count-(retry==null ? 0 : 2)).ToList();
            if (editLines && past.Count>0) {
                var source=Creations.Source(past.Last().Text,".html");
                view.Previous=WebEdits.Numbered(source,WebEdits.ScriptScope(source,prompt));
            } else {
                view.AllowOmit=repairMode!=FixPage && past.Count>0;
                view.Previous=string.Join("\n\n",past.Select(t=>(t.Role=="user"?"You\n":"Arcane\n")+t.Text));
            }
            int context=FileContext>0 ? FileContext : ServerContext>0 ? ServerContext : DefaultServerContext;
            int budget=(int)Math.Min(32000,Math.Max(400L,(long)context*6/5 - prompt.Length - view.Instructions.Length));
            view.Material=editLines ? "" : ProjectExcerpts.Select(workspace.Sources,prompt,budget,out view.Summary);
            if (lookup) view.OfferFocus(workspace.Sources,budget);
            if (webPage) {
                var savedPage=LastWebPage(past);
                if (view.Material.Length!=0) {
                    view.WebSources=workspace.SelectedSourcesId();
                    // Existing browser state can silently replace new spreadsheet values.
                    view.OfferFreshData=view.FreshBrowserData=savedPage!=null && savedPage.WebSources!=view.WebSources;
                } else {
                    // A line edit of an unsaved page must keep the pending choice.
                    var prior=past.LastOrDefault();
                    var basis=prior!=null && UnsavedPage(prior)!=null ? prior : savedPage;
                    view.WebSources=basis?.WebSources;
                    view.FreshBrowserData=basis?.Creation==null && basis?.FreshBrowserData==true;
                }
            }
            if ((server!=null || view.Material.Length>0) && !ReviewProject(view)) return null;
            return view;
        }

        bool ReviewProjectDialog(ProjectRequestReview review)
        {
            bool send=false;
            ProjectReviewWindow(review,()=>send=true).ShowDialog();
            return send;
        }

        internal Window ProjectReviewWindow(ProjectRequestReview review,Action accept)
        {
            var dialog=ProjectDialog("Review project message",out var panel,out var actions);
            dialog.Width=Math.Min(640,SystemParameters.WorkArea.Width-16);
            AppHint(panel,review.Destination).FontWeight=FontWeights.SemiBold;
            AppHint(panel,server==null ? "This model runs on your PC." :
                "This server can retain what you send. Check the destination and remove sensitive material first.");
            void Section(string name,string text,bool expanded=false,bool sources=false) {
                if (string.IsNullOrEmpty(text)) return;
                var content=new StackPanel();
                var field=AppField(content,140);
                field.IsReadOnly=true;
                field.Text=text;
                System.Windows.Automation.AutomationProperties.SetName(field,name);
                var section=new Expander {Header=name,Content=content,IsExpanded=expanded,Margin=new Thickness(0,4,0,4)};
                if (sources && review.CanFind) {
                    AppHint(panel,"Find a name, ID or phrase in checked sources. Only the source text shown below goes into this request.");
                    var row=new DockPanel();
                    panel.Children.Add(row);
                    var find=AppAction(row,"Find lines");
                    find.Name="FindSourceLines";
                    DockPanel.SetDock(find,Dock.Right);
                    var input=new StackPanel {Margin=new Thickness(0,0,6,0)};
                    row.Children.Add(input);
                    var query=AppField(input);
                    query.Name="SourcePhrase";
                    query.TextWrapping=TextWrapping.NoWrap;
                    query.Text=review.FocusKey ?? "";
                    System.Windows.Automation.AutomationProperties.SetName(query,"Phrase in checked sources");
                    var note=AppHint(panel,"");
                    note.Name="SourceFindStatus";
                    note.Visibility=Visibility.Collapsed;
                    var label=new TextBlock {Text=review.FocusLabel,TextWrapping=TextWrapping.Wrap};
                    var focus=new CheckBox {Name="FocusSources",IsChecked=review.FocusLabel!=null,Margin=new Thickness(0,8,0,4),
                        Content=label,Visibility=review.FocusLabel==null ? Visibility.Collapsed : Visibility.Visible,
                        ToolTip="Uncheck to restore the broader excerpts."};
                    panel.Children.Add(focus);
                    field.Name="SourcePreview";
                    void Refresh() {
                        review.ChooseFocus(focus.IsChecked==true);
                        section.Header=review.Summary;
                        field.Text=review.Material;
                        field.ScrollToHome();
                        System.Windows.Automation.AutomationProperties.SetName(field,review.Summary);
                    }
                    void Search() {
                        if (!review.Find(query.Text,out string problem)) {
                            note.Text=problem+" Preview unchanged.";
                            note.Visibility=Visibility.Visible;
                            return;
                        }
                        note.Visibility=Visibility.Collapsed;
                        label.Text=review.FocusLabel;
                        focus.Visibility=Visibility.Visible;
                        focus.IsChecked=true;
                        section.IsExpanded=true;
                        Refresh();
                    }
                    find.Click+=(_,e)=>Search();
                    query.KeyDown+=(_,e)=>{ if (e.Key==System.Windows.Input.Key.Enter) { e.Handled=true; Search(); } };
                    focus.Checked+=(_,e)=>Refresh();
                    focus.Unchecked+=(_,e)=>Refresh();
                }
                panel.Children.Add(section);
            }
            if (review.AllowOmit) {
                var include=new CheckBox {Content="Include previous chat for this message",IsChecked=true,Margin=new Thickness(0,9,0,4)};
                include.Unchecked+=(_,e)=>review.IncludePrevious=false;
                include.Checked+=(_,e)=>review.IncludePrevious=true;
                panel.Children.Add(include);
            }
            if (review.OfferFreshData) {
                var fresh=new CheckBox {Name="FreshBrowserData",Content="Start this version with fresh browser data",
                    IsChecked=review.FreshBrowserData,Margin=new Thickness(0,6,0,0)};
                fresh.Unchecked+=(_,e)=>review.FreshBrowserData=false;
                fresh.Checked+=(_,e)=>review.FreshBrowserData=true;
                panel.Children.Add(fresh);
                AppHint(panel,"Saved browser values can override the new sources. Earlier versions keep their data. Uncheck to share that data with this version.");
            }
            Section("Message",review.Request,true);
            Section("System prompt",Options.SystemPrompt);
            Section("Project instructions",review.Instructions);
            Section(review.Summary ?? "Sources",review.Material,true,true);
            Section("Previous text available to the model",review.Previous);
            AppHint(panel,"Long chats may be shortened. Source excerpts apply to this request. Earlier replies may quote sources.");
            AppAction(actions,"Back",dialog.Close);
            AppAction(actions,server==null ? "Use sources" : "Send to server",()=>{accept();dialog.Close();},true).Name="SendProject";
            return dialog;
        }
    }
}
