using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ArcaneDesktop
{
    // Suggestions only. Use the same file and starter recognizers as Send
    // so the draft has exactly the behavior the guide described.
    internal sealed class TaskAdvice
    {
        internal readonly string Title,Detail,Format;
        internal readonly bool Project;
        internal TaskAdvice(string title,string detail,string format="",bool project=false)
        {
            Title=title;
            Detail=detail;
            Format=format;
            Project=project;
        }

        internal static TaskAdvice Suggest(string goal,bool connected,bool vision,bool plain)
        {
            if (!plain) return new TaskAdvice("Switch to plain chat",
                "Open Chat options and choose Chat, text output and no tools to prepare a task.");
            if (string.IsNullOrWhiteSpace(goal)) return new TaskAdvice("Start with a short question",
                "Try a small local model for everyday questions. A larger model can help with long documents or code.");
            goal=goal.Trim();
            if (!connected && Starter.Match(goal,()=>null)!=null)
                return new TaskAdvice("Ready offline · No model needed",
                    "Send the draft to make a built-in project on this PC. The result will open from Creations.",null);
            var format=Creations.Intent(goal,null);
            if (format!=null && format!=".txt") {
                if (Creations.IsScript(format)) return new TaskAdvice("Use a model that writes code",
                    "Ask for a short "+Creations.ScriptLanguage(format)+" script. Review it before saving. Arcane never runs it for you.",format);
                if (format==".scad") return new TaskAdvice("Use a coding model for 3D",
                    "Ask for an OpenSCAD design. Check the dimensions in a 3D viewer before printing.",format);
                return new TaskAdvice("Use a coding model for this web app",
                    "Small chat models can miss interactive details. Ask for a short offline page, then test the controls in your browser.",format);
            }
            if (Regex.IsMatch(goal,@"(?i)\b(?:pdfs?|files?|folders?|spreadsheets?|documents?|reports?|docx|xlsx|pptx|csv)\b") && format==null)
                return new TaskAdvice("Keep the files together in Projects",
                    "Name the project, choose Keep current chat and add your files. Check which excerpts the model will see.",project:true);
            if (Regex.IsMatch(goal,@"(?i)\b(?:screenshots?|photos?|images?|camera|pictures?)\b") && format==null)
                return vision ? new TaskAdvice("Image input is available",
                    "Attach the image to your draft with the paperclip. Review it for private details before sending.") :
                    new TaskAdvice("Choose a model with image input",
                    "Look for a model that accepts images or connect to a vision server. You can also describe what you see in words.");
            if (format==".txt") return new TaskAdvice("Draft a document",
                "Give the topic, audience and approximate length. A short first draft is easier for a small model.",format);
            if (Regex.IsMatch(goal,@"(?i)\b(?:debug|coding|programming|python|javascript|powershell|code)\b"))
                return new TaskAdvice("Use a model that writes code",
                    "Include a small example and the expected result. Remove passwords and keys first. Verify the answer before running code.");
            return new TaskAdvice("Use a text chat",
                "For a quick answer, start with a small model. Add any important details and specify how long the answer should be.");
        }

        internal static string Setup(bool configured,int? gpu,bool mismatched=false) =>
            Setup(configured,gpu,mismatched,Catalog.Choices);

        internal static string Setup(bool configured,int? gpu,bool mismatched,IEnumerable<Catalog> choices)
        {
            if (!gpu.HasValue) return "Checking Intel graphics on this PC…";
            if (gpu==0) return "No Intel graphics detected. Check your driver or connect to a B70 server. Offline starters work on this PC.";
            if (mismatched) return "The B70 engine requires a B70. Check Graphics details and your engine in Model library.";
            string message=configured ? "" : "Choose or install an engine in Model library. ";
            if (gpu==4) return message+"Multiple Intel GPUs detected. Check your GPU index in Engine settings.";
            if (gpu==3) return message+"This Intel GPU is unverified. Check Graphics details before loading a model.";
            var choice=Catalog.FindCompactStarter(choices);
            if (choice==null)
                return message+(gpu==2 ? "B70 Windows support is experimental. " : "")+
                    "Choose a local GGUF file, use a verified bundle, or connect to a B70 server in Model library.";
            return message+(gpu==2 ? "B70 Windows support is experimental. " : "")+
                "Look for Try first in Model library. One small option is "+choice.Name+" ("+
                Math.Round(choice.Size/1048576.0)+" MiB).";
        }
    }

    internal sealed partial class ChatWindow
    {
        // Keep the unfinished goal available when the user leaves for setup.
        // It never enters a chat until they explicitly prepare a draft.
        string unfinishedGoal;

        internal void OpenTaskGuide()
        {
            if (!closing && !Editing && !Busy && Window.OwnedWindows.Count==0) TaskGuideDialog().ShowDialog();
        }

        internal Window TaskGuideDialog()
        {
            var dialog=AppDialog("Help me choose",out var panel);
            dialog.Width=Math.Min(548,SystemParameters.WorkArea.Width-16);
            var destination=server;
            string chosen=model,remote=server?.Model;
            bool connected=destination!=null;
            bool local=!connected && model!=null && (Engine?.Alive==true || browserModel!=null);

            AppHint(panel,"Describe what you want to do, or try an example.");
            var goal=AppField(panel,64);
            goal.Name="GuideGoal";
            AutomationProperties.SetName(goal,"What would you like to do?");
            goal.Text=unfinishedGoal ?? "";
            unfinishedGoal=null;

            var samples=new WrapPanel {Margin=new Thickness(0,6,0,0)};
            panel.Children.Add(samples);
            void Example(Panel row,string id,string label,string request) {
                var button=AppAction(row,label,()=>{
                    goal.SelectAll();
                    goal.SelectedText=request;
                    goal.CaretIndex=goal.Text.Length;
                    goal.Focus();
                });
                button.Name="Guide"+id;
                button.ToolTip=request;
                button.Padding=new Thickness(9,5,9,5);
                button.Margin=new Thickness(0,0,4,3);
                button.BorderBrush=Brush("Line");
                button.Background=System.Windows.Media.Brushes.White;
                button.Foreground=Brush("Violet");
                button.FontSize=13;
            }
            Example(samples,"Explain","Explain","Explain why the sky is blue in two sentences.");
            Example(samples,"Files","Compare files","Compare these documents and list the main differences.");
            Example(samples,"Web","Web app","Build a tip calculator with a bill amount and a tip percentage.");
            Example(samples,"Script","Script","Write a Python script that counts words in a text file.");
            Example(samples,"Photo","Photo","Describe what you see in this photo.");

            if (!connected && PlainChat) {
                var offline=new WrapPanel {Margin=new Thickness(0,3,0,0)};
                panel.Children.Add(offline);
                offline.Children.Add(new TextBlock {Text="No model needed",Style=(Style)Window.FindResource("Label"),
                    Margin=new Thickness(0,0,9,3),VerticalAlignment=VerticalAlignment.Center});
                Example(offline,"Calendar","Calendar",Starter.Calendar);
                Example(offline,"Game","Game",Starter.Game);
                Example(offline,"Tray","3D tray",Starter.Tray);
            }
            var card=new StackPanel();
            panel.Children.Add(new Border {Child=card,Background=Brush("Pale"),CornerRadius=new CornerRadius(12),
                Padding=new Thickness(15,12,15,4),Margin=new Thickness(0,10,0,4)});
            var heading=new TextBlock {Name="GuideAdvice",FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,
                Foreground=Brush("Violet"),FontSize=16};
            card.Children.Add(heading);
            var details=AppHint(card,"");
            details.Foreground=Brush("Ink");
            string setup=connected ? "Send uses "+destination.Address+". The provider may keep your message and charge for use." :
                local ? "On this PC · "+System.IO.Path.GetFileNameWithoutExtension(model) :
                TaskAdvice.Setup(false,null);
            var route=AppHint(panel,setup);
            route.Name="GuideRoute";
            void Route(TaskAdvice advice) {
                route.Text=advice.Format==null ? "No download or connection needed. You can edit the draft before sending." : setup;
            }
            if (!local && !connected) {
                dialog.Loaded+=async (_,e)=>{
                    try {
                        var devices=await Task.Run(Hardware.Discover);
                        int gpu=Hardware.Recommendation(devices);
                        setup=TaskAdvice.Setup(Preferences.IsEngine(settings.Engine),gpu,
                            settings.Edition=="b70" && (gpu==1 || gpu==3));
                    } catch (Exception) {
                        setup="Open Model library to check your engine and Intel graphics.";
                    }
                    if (dialog.IsVisible) Route(Advice());
                };
            }
            var navigation=new WrapPanel();
            panel.Children.Add(navigation);
            bool Unchanged() => !closing && !Busy && !Editing && destination==server &&
                model==chosen && remote==server?.Model;
            var footer=new WrapPanel {HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
            panel.Children.Add(footer);
            var warning=AppHint(panel,"");
            warning.Foreground=System.Windows.Media.Brushes.SaddleBrown;
            void Error(string message) {
                warning.Text=message;
                warning.Visibility=string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
            }
            bool Ready() {
                if (Unchanged()) return true;
                Error("The chat changed or is busy. Close the guide and try again.");
                return false;
            }
            void Link(string id,string label,Action next) {
                var link=AppAction(navigation,label,()=>{
                    if (!Ready()) return;
                    if (SelectedText.Problem(goal.Text,2048)==null) unfinishedGoal=goal.Text;
                    dialog.Close();
                    FullWindow();
                    next();
                });
                link.Name="Guide"+id;
                link.Padding=new Thickness(8,6,8,6);
                link.Foreground=Brush("Violet");
            }
            if (!connected) Link("Library","Model library",()=>ShowLibrary(true));
            Link("Server",connected ? "Change server…" : "B70 or other server…",OpenServerDialog);
            Link("Projects","Projects",()=>OpenWorkspaces());
            if (!PlainChat) Link("Options","Chat options",()=>EditOptions(Options,sessionLimit));
            AppAction(footer,"Cancel",dialog.Close).Name="GuideCancel";
            var prepare=AppAction(footer,"Prepare draft",primary:true);
            prepare.Name="GuidePrepare";
            TaskAdvice Advice() => TaskAdvice.Suggest(goal.Text,connected,Caps.Images,PlainChat);
            void Update() {
                var error=SelectedText.Problem(goal.Text,2048);
                var advice=error==null ? Advice() : TaskAdvice.Suggest("",connected,false,PlainChat);
                heading.Text=advice.Title;
                details.Text=advice.Detail;
                Route(advice);
                prepare.IsEnabled=error==null && PlainChat;
                prepare.Content=advice.Project ? "Draft and open Projects" : "Prepare draft";
                Error(goal.Text.Length==0 ? null : error);
            }
            prepare.Click+=(_,e)=>{
                if (!Ready() || !PlainChat || SelectedText.Problem(goal.Text,2048)!=null) return;
                var advice=Advice();
                var draft=new List<Turn>();
                SelectChat(draft);
                if (History!=draft) {
                    Error("The current project could not be saved. Your previous draft is unchanged.");
                    return;
                }
                dialog.Close();
                ChooseFormat(advice.Format);
                Draft(goal.Text);
                Notice("Your draft is ready. Review it before sending.",true);
                if (advice.Project) OpenWorkspaces();
            };
            goal.TextChanged+=(_,e)=>Update();
            dialog.Loaded+=(_,e)=>goal.Focus();
            Update();
            return dialog;
        }
    }
}
