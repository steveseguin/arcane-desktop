using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace ArcaneDesktop
{
    internal sealed partial class ChatWindow
    {
        const string ProjectConsent="Named projects keep text chat, drafts, instructions and source copies under your Windows account, even with Save chats off. Creations remain separate files in Documents.";

        static WrapPanel ProjectActions(StackPanel panel)
        {
            var actions=new WrapPanel {Margin=new Thickness(0,6,0,6)};
            panel.Children.Add(actions);
            return actions;
        }

        // Keep the decision visible when the review grows or a section opens.
        Window ProjectDialog(string title,out StackPanel panel,out WrapPanel actions)
        {
            var dialog=AppDialog(title,out panel);
            panel.Margin=new Thickness(24,20,24,12);
            var scroll=(ScrollViewer)dialog.Content;
            dialog.Content=null;
            var layout=new Grid {Background=Window.Background};
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            layout.Children.Add(scroll);
            actions=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(18,10,24,12)};
            var footer=new Border {Child=actions,BorderBrush=Brush("Pale"),BorderThickness=new Thickness(0,1,0,0)};
            Grid.SetRow(footer,1);
            layout.Children.Add(footer);
            dialog.Content=layout;
            return dialog;
        }

        TextBox ProjectField(StackPanel panel,string name,string value,int height,int limit)
        {
            var box=AppField(panel,height);
            box.MaxLength=limit;
            box.Text=value ?? "";
            AutomationProperties.SetName(box,name);
            return box;
        }

        internal void OpenWorkspaces()
        {
            if (Busy || Editing) return;
            FullWindow();
            Attempt(()=>WorkspaceList().ShowDialog());
        }

        internal Window WorkspaceList()
        {
            var dialog=ProjectDialog("Projects",out var panel,out var footer);
            dialog.Width=Math.Min(580,SystemParameters.WorkArea.Width-16);
            AppHint(panel,ProjectConsent);
            AppHint(panel,"New project name").FontWeight=FontWeights.SemiBold;
            var name=ProjectField(panel,"New project name","",36,80);
            name.Name="NewProjectName";
            var actions=ProjectActions(panel);
            var warning=AppHint(panel,"");
            warning.Foreground=Brushes.SaddleBrown;
            warning.Visibility=Visibility.Collapsed;
            void RunAction(Action work) {
                try { work(); }
                catch (Exception e) { warning.Text=e.Message;warning.Visibility=Visibility.Visible;warning.BringIntoView(); }
            }
            void Create(bool keep) {
                RunAction(()=>{
                    if (string.IsNullOrWhiteSpace(name.Text)) {name.Focus();throw new ArgumentException("Enter a project name.");}
                    CreateWorkspace(name.Text,keep);
                    dialog.Close();
                    WorkspaceDetails();
                });
            }
            AppAction(actions,"New project",()=>Create(false),true).Name="CreateWorkspace";
            if (workspace==null && (History.Count>0 || Prompt.Text.Length>0))
                AppAction(actions,"Keep current chat",()=>Create(true)).ToolTip="Make a project copy of this chat and text draft";
            AppAction(actions,"Add files…",()=>{ dialog.Close();ChooseDocuments(false); });
            AppAction(actions,"Add folder…",()=>{ dialog.Close();ChooseDocuments(true); });
            if (workspace!=null) {
                AppAction(actions,"Save a copy",()=>RunAction(()=>{
                    SaveProjectCopy(name.Text);
                    dialog.Close();
                })).Name="SaveProjectCopy";
                if (projectDirty) AppAction(actions,"Discard unsaved changes…",()=>{
                    if (MessageBox.Show(dialog,"Leave this project and discard unsaved changes? You can open the last saved version from Projects.",
                        "Leave project",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                    draftSave.Stop();
                    workspace=null;
                    projectDirty=false;
                    RestoreChat(new List<Turn>());
                    dialog.Close();
                });
            }
            var searchLabel=AppHint(panel,"Search project names, messages and source filenames");
            searchLabel.FontWeight=FontWeights.SemiBold;
            var filter=ProjectField(panel,"Find projects","",36,80);
            filter.ToolTip="Search names, instructions, messages and source names";
            var list=new StackPanel();
            panel.Children.Add(list);
            var projects=new List<(string id,string name,string search,int count,int sources)>();
            int unreadable=0;
            foreach (var id in projectStore.Ids()) {
                try {
                    var p=projectStore.Load(id);
                    var search=p.Name+"\n"+p.Instructions+"\n"+string.Join("\n",p.Sources.Select(s=>s.Name))+
                        "\n"+string.Join("\n",p.Messages.Select(m=>m.Text));
                    projects.Add((id,p.Name,search,p.Messages.Count/2,p.Sources.Count));
                } catch (Exception) { unreadable++; }
            }
            if (unreadable>0) AppHint(panel,unreadable+" project(s) could not be read. Their files are unchanged.");
            void Render() {
                list.Children.Clear();
                foreach (var p in projects.Where(p=>p.search.IndexOf(filter.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0)) {
                    var row=new DockPanel {Margin=new Thickness(0,6,0,0)};
                    var more=More("Project options for "+p.name,menu=>{
                        Choice(menu,"Sources and instructions",()=>RunAction(()=>{
                            OpenWorkspace(p.id);
                            if (workspace?.Id!=p.id) return;
                            dialog.Close();
                            WorkspaceDetails();
                        }));
                        Choice(menu,"Delete project…",()=>RunAction(()=>{
                            var selected=workspace?.Id==p.id ? workspace : projectStore.Load(p.id);
                            if (MessageBox.Show(dialog,"Delete “"+selected.Name+"” and its chat, draft, instructions and source copies? Original documents, creations and paired jobs remain.",
                                "Delete project",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
                            projectStore.Delete(selected);
                            if (workspace==selected) {
                                draftSave.Stop();
                                workspace=null;
                                projectDirty=false;
                                RestoreChat(new List<Turn>());
                            }
                            projects.Remove(p);
                            Render();
                        }));
                    });
                    more.Style=(Style)Window.FindResource(typeof(Button));
                    DockPanel.SetDock(more,Dock.Right);
                    row.Children.Add(more);
                    var open=new Button {Style=(Style)Window.Resources["Tile"],HorizontalContentAlignment=HorizontalAlignment.Stretch,
                        Padding=new Thickness(12,9,12,9)};
                    var body=new StackPanel();
                    body.Children.Add(new TextBlock {Text=p.name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
                    body.Children.Add(new TextBlock {Text=(workspace?.Id==p.id ? "Open  ·  " : "")+
                        p.count+(p.count==1 ? " exchange" : " exchanges")+"  ·  "+p.sources+(p.sources==1 ? " source" : " sources"),
                        FontSize=12,Foreground=Brush("Muted")});
                    open.Content=body;
                    AutomationProperties.SetName(open,"Open "+p.name);
                    open.Click+=(_,e)=>RunAction(()=>{OpenWorkspace(p.id);if (workspace?.Id==p.id) dialog.Close();});
                    row.Children.Add(open);
                    list.Children.Add(row);
                }
                if (list.Children.Count==0) AppHint(list,projects.Count>0?"No matching projects.":"Your projects will appear here.");
            }
            if (projects.Count==0) searchLabel.Visibility=filter.Visibility=Visibility.Collapsed;
            else {
                filter.TextChanged+=(_,e)=>Render();
            }
            Render();
            AppAction(footer,"Close",dialog.Close);
            return dialog;
        }

        void WorkspaceDetails()
        {
            if (workspace==null || Busy) return;
            Attempt(()=>SourceDialog().ShowDialog());
        }

        internal void SaveProjectCopy(string name)
        {
            if (workspace==null || Busy || string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Enter a name for the project copy.");
            var copy=new NamedProject {Name=name.Trim(),Instructions=workspace.Instructions,
                Sources=workspace.Sources.Select(CopySource).ToList()};
            copy.Capture(History,Prompt.Text,makeFormat);
            projectStore.Save(copy);
            ActivateWorkspace(copy);
            Notice("Saved a separate project. Both projects refer to the same files in Creations.",true);
        }

        static NamedProject.Source CopySource(NamedProject.Source s) =>
            new NamedProject.Source {Name=s.Name,Text=s.Text,Selected=s.Selected};

        void PreviewDocument(string name,string value)
        {
            var dialog=ProjectDialog(name,out var panel,out var footer);
            dialog.Width=Math.Min(680,SystemParameters.WorkArea.Width-16);
            var body=ProjectField(panel,"Extracted text with line numbers",
                string.Join("\n",value.Replace("\r\n","\n").Replace('\r','\n').Split('\n').Select((s,i)=>(i+1)+"   "+s)),380,0);
            body.IsReadOnly=true;
            AppAction(footer,"Close",dialog.Close);
            dialog.ShowDialog();
        }

        internal Window SourceDialog(ProjectDocuments.Result imported=null)
        {
            var current=workspace;
            var dialog=ProjectDialog(imported==null?"Project sources":"Review files",out var panel,out var actions);
            dialog.Width=Math.Min(600,SystemParameters.WorkArea.Width-16);
            if (current==null) AppHint(panel,ProjectConsent+" This starts a new project. Your existing chat stays separate.");
            var entries=(current?.Sources ?? new List<NamedProject.Source>()).Select(CopySource).ToList();
            var toReplace=new Dictionary<NamedProject.Source,NamedProject.Source>();
            var incoming=new HashSet<NamedProject.Source>();
            if (imported!=null) {
                foreach (var doc in imported.Files) {
                    var entry=new NamedProject.Source {Name=doc.Name,Text=doc.Text,Selected=true};
                    var match=entries.FirstOrDefault(x=>x.Name.Equals(doc.Name,StringComparison.OrdinalIgnoreCase));
                    if (match!=null) {
                        toReplace[entry]=match;
                        entries.Remove(match);
                    }
                    incoming.Add(entry);
                    entries.Add(entry);
                }
                if (imported.Warnings.Count>0) {
                    var warnings=new StackPanel();
                    AppHint(warnings,string.Join("\n",imported.Warnings)).Foreground=Brushes.SaddleBrown;
                    panel.Children.Add(new Expander {Header="Skipped files ("+imported.Warnings.Count+")",Content=warnings,IsExpanded=imported.Files.Count==0});
                }
                if (incoming.Count==0) {
                    AppHint(panel,"No text was imported. Choose a local document with selectable text.");
                    AppAction(actions,"Close",dialog.Close);
                    return dialog;
                }
            }
            AppHint(panel,"Project name");
            var name=ProjectField(panel,"Project name",current?.Name ?? Creations.Title(Path.GetFileNameWithoutExtension(entries.FirstOrDefault()?.Name ?? "My project")),36,80);
            name.Name="WorkspaceName";
            AppHint(panel,"Instructions · included with each project message");
            var notes=ProjectField(panel,"Project instructions",current?.Instructions,64,4000);
            notes.Name="WorkspaceInstructions";
            AppHint(panel,imported==null ? "Checked sources contribute relevant excerpts. Review each message before sending." :
                "Only checked new files are imported. Check extracted text for private details. Matching names replace the previous copy.");
            var list=new StackPanel();
            var selection=ProjectActions(panel);
            var checks=new List<CheckBox>();
            AppAction(selection,"Select all",()=>checks.ForEach(c=>c.IsChecked=true));
            AppAction(selection,"Clear selection",()=>checks.ForEach(c=>c.IsChecked=false)).Name="ClearSources";
            list.Name="SourceList";
            panel.Children.Add(new ScrollViewer {Content=list,MaxHeight=210,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            void Render() {
                list.Children.Clear();
                checks.Clear();
                foreach (var source in entries.OrderByDescending(s=>incoming.Contains(s))) {
                    var row=new DockPanel {Margin=new Thickness(0,1,0,1)};
                    void Action(string title,Action handler) {
                        var b=ActionButton(title,handler);
                        b.Style=(Style)Window.FindResource(typeof(Button));
                        DockPanel.SetDock(b,Dock.Right);
                        row.Children.Add(b);
                    }
                    if (!incoming.Contains(source)) Action("Remove",()=>{ entries.Remove(source);Render(); });
                    Action("View",()=>PreviewDocument(source.Name,source.Text));
                    var label=source.Name+(toReplace.ContainsKey(source) ? " · replace" : incoming.Contains(source) ? " · new" : "");
                    var check=new CheckBox {Content=new TextBlock {Text=label,TextTrimming=TextTrimming.CharacterEllipsis},IsChecked=source.Selected,
                        VerticalAlignment=VerticalAlignment.Center,ToolTip=label+" · "+source.Text.Length.ToString("N0")+" characters"};
                    AutomationProperties.SetName(check,label);
                    check.Checked+=(_,e)=>source.Selected=true;
                    check.Unchecked+=(_,e)=>source.Selected=false;
                    checks.Add(check);
                    row.Children.Add(check);
                    list.Children.Add(row);
                }
                selection.Visibility=entries.Count==0?Visibility.Collapsed:Visibility.Visible;
            }
            Render();
            var warning=AppHint(panel,"");
            warning.Foreground=Brushes.SaddleBrown;
            warning.Visibility=Visibility.Collapsed;
            void Save(Action after=null) {
                try {
                    if (Busy || current!=workspace) throw new IOException("The current project changed. Reopen this dialog.");
                    if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("Enter a project name.");
                    if (imported!=null && !incoming.Any(s=>s.Selected)) throw new ArgumentException("Choose at least one new file to import.");
                    var copy=new NamedProject {Id=current?.Id ?? Guid.NewGuid().ToString("N"),Name=name.Text.Trim(),
                        Instructions=notes.Text.Trim(),Revision=current?.Revision,Receipts=current?.Receipts ?? new List<string>()};
                    foreach (var entry in entries) {
                        if (!incoming.Contains(entry) || entry.Selected) copy.Sources.Add(entry);
                        else if (toReplace.TryGetValue(entry,out var old)) {
                            old.Selected=false;
                            copy.Sources.Add(old);
                        }
                    }
                    if (current!=null) copy.Capture(History,Prompt.Text,makeFormat);
                    projectStore.Save(copy);
                    if (current==null) ActivateWorkspace(copy);
                    else {
                        workspace=copy;
                        draftSave.Stop();
                        projectDirty=false;
                        Refresh();
                    }
                    dialog.Close();
                    if (imported!=null) Notice("Sources ready. Ask a question, compare the files or use Make to create something.",true);
                } catch (Exception ex) { warning.Text=ex.Message;warning.Visibility=Visibility.Visible;warning.BringIntoView();return; }
                after?.Invoke();
            }
            if (imported==null) {
                var add=ProjectActions(panel);
                AppAction(add,"Add files…",()=>Save(()=>ChooseDocuments(false)));
                AppAction(add,"Add folder…",()=>Save(()=>ChooseDocuments(true)));
                AppAction(add,"Delegate…",()=>Save(()=>Attempt(()=>PrepareDelegation())));
                if (CurrentFile(History)!=null) AppAction(add,"Open folder",()=>Reveal(CurrentFile(History)));
            }
            AppAction(actions,"Cancel",dialog.Close);
            AppAction(actions,imported==null?"Save changes":"Import selected",()=>Save(),true).Name="SaveSources";
            return dialog;
        }

        void PrepareDelegation()
        {
            var task=Prompt.Text;
            if (workspace.Sources.Any(s=>s.Selected) && MessageBox.Show(Window,
                "Include selected source excerpts in the editable task? Check them before you choose a computer. The project chat and instructions stay here.",
                "Prepare a task",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                task+="\n\n"+ProjectExcerpts.Select(workspace.Sources,task,Math.Max(400,1700-task.Length),out _);
            DelegateProject(workspace.Id,task);
        }

        void ChooseDocuments(bool folder)
        {
            if (Busy) return;
            if (folder) {
                using (var picker=new System.Windows.Forms.FolderBrowserDialog {Description="Choose a local folder to review",ShowNewFolderButton=false}) {
                    if (picker.ShowDialog()==System.Windows.Forms.DialogResult.OK) ReviewDocuments(new[]{picker.SelectedPath});
                }
            } else {
                var picker=new OpenFileDialog {Multiselect=true,Title="Review documents for a project",Filter="Documents, spreadsheets and source code|*.*"};
                if (picker.ShowDialog(Window)==true) ReviewDocuments(picker.FileNames);
            }
        }

        async void ReviewDocuments(string[] paths)
        {
            if (Busy || paths.Length==0) return;
            var target=History;
            try {
                Notice("Reading local documents…",true);
                var files=await Task.Run(()=>ProjectDocuments.Read(paths));
                if (closing || Busy || History!=target || Editing || Window.OwnedWindows.Count!=0) {
                    if (!closing) Notice("The active chat changed. Select the files again to review them.");
                    return;
                }
                Notice("");
                SourceDialog(files).ShowDialog();
            } catch (Exception ex) { Notice("Could not load these documents. "+ex.Message); }
        }

        void ProjectFromFile(string file)
        {
            var name=Path.GetFileNameWithoutExtension(file);
            if (MessageBox.Show(Window,"Keep "+name+" in a named project on this PC? "+ProjectConsent+
                " Review the text before sending it to any model.","Open in Projects",MessageBoxButton.YesNo,
                MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            var text=Starter.Read(creations,file)?.Hint;
            if (text==null) {
                text=Encoding.UTF8.GetString(creations.Read(file,128*1024));
                if (Path.GetExtension(file)==".html") text=Creations.Original(text);
            }
            var project=new NamedProject {Name=Creations.Title(name)};
            project.Capture(new List<Turn>{new Turn("user","Continue "+name+"."),new Turn("assistant",text){Creation=file}},"",null);
            if (projectDirty && !SaveWorkspace()) return;
            projectStore.Save(project);
            ActivateWorkspace(project);
        }
    }
}
