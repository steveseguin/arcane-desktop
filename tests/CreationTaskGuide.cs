using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using ArcaneDesktop;

internal static partial class Smoke
{
    static void TaskGuideTests()
    {
        TaskAdvice Advice(string goal) => TaskAdvice.Suggest(goal,false,false,true);
        Check(Advice(Starter.Game).Format==null && Advice(Starter.Calendar).Format==null &&
            Advice(Starter.Tray).Format==null && Advice("Plan February 2027").Format==null &&
            Advice("Plan my birthday").Format=="" && Advice("Make a tip calculator").Format==".html" &&
            Advice("Write a Python script for renaming files").Format==".py",
            "task guide matches starter and generated file formats to the actual request");
        Check(Advice("compare these spreadsheets").Project && Advice("Summarize this PDF").Project &&
            !Advice("Make a web app for two files").Project && Advice("Explain this picture").Title.Contains("Choose") &&
            TaskAdvice.Suggest("Explain this picture",true,true,true).Title.Contains("available") &&
            TaskAdvice.Suggest(Starter.Calendar,true,false,true).Format!=null,
            "task guide separates project input from output and uses current image and starter availability");
        Check(TaskAdvice.Setup(false,0).Contains("No Intel") && TaskAdvice.Setup(false,1).Contains("install") &&
            TaskAdvice.Setup(true,1).Contains(Catalog.FindCompactStarter().Name) &&
            !TaskAdvice.Setup(true,1).Contains(Catalog.Choices[0].Name) &&
            TaskAdvice.Setup(true,2).Contains("experimental") &&
            TaskAdvice.Setup(true,2).Contains(Catalog.FindCompactStarter().Name) &&
            TaskAdvice.Setup(true,3).Contains("unverified") && TaskAdvice.Setup(true,4).Contains("index") &&
            TaskAdvice.Setup(true,1,true).Contains("B70 engine requires"),
            "task guide distinguishes missing engines, known adapters, incompatible engines and unverified hardware");

        var dir=Directory.CreateDirectory(Path.GetFullPath("build/task-guide-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest"){CreationsRoot=Path.Combine(dir,"files")};
        var chat=new ChatWindow(prefs);
        try {
            var original=chat.History;
            chat.Prompt.Text="Unfinished question";
            chat.Prompt.Select(1,5);
            var dialog=chat.TaskGuideDialog();
            T Find<T>(string id) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,"Guide"+id);
            void Click(string id) => Find<Button>(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!Find<Button>("Prepare").IsEnabled && Find<Button>("Library")!=null && Find<Button>("Server")!=null &&
                Find<Button>("Projects")!=null,"task guide offers setup without a model or a task");
            Click("Files");
            Check(Find<Button>("Prepare").Content.ToString().Contains("Projects"),"file question offers a draft and project setup");
            Click("Web");
            Check(Find<TextBlock>("Advice").Text.Contains("web app") && chat.Prompt.Text=="Unfinished question",
                "trying an example leaves the original message alone");
            Snapshot(dialog,"task-guide",532,548);
            var requested=Find<TextBox>("Goal").Text;
            Click("Prepare");
            Check(chat.History.Count==0 && chat.History!=original && chat.Prompt.Text==requested &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().Contains("Web app") &&
                !Directory.Exists(prefs.CreationsRoot),"guided draft does not load, send or save a page");
            chat.SelectChat(original);
            Check(chat.Prompt.Text=="Unfinished question" && chat.Prompt.SelectionStart==1 && chat.Prompt.SelectionLength==5,
                "the previous draft and selection survive onboarding");
            dialog=chat.TaskGuideDialog();
            Click("Game");
            Check(Find<TextBlock>("Route").Text.Contains("No download"),"offline examples skip model setup advice");
            Click("Prepare");
            Check(chat.History.Count==0 && chat.Prompt.Text==Starter.Game &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().StartsWith("Make") &&
                !Directory.Exists(prefs.CreationsRoot),"offline examples prepare a local draft before any file is created");
            dialog=chat.TaskGuideDialog();
            Click("Explain");
            chat.SwitchServer(new ArcaneServer("http://127.0.0.1:8099"){Model="Test model"});
            Click("Prepare");
            Check(chat.Prompt.Text=="","a pending task cannot follow a changed destination");
            Click("Cancel");
            dialog=chat.TaskGuideDialog();
            Check(Find<Button>("Library")==null && Find<Button>("Game")==null &&
                Find<TextBlock>("Route").Text.Contains(chat.server.Address) && Find<TextBlock>("Route").Text.Contains("charge"),
                "connected task guide shows the endpoint and cost warning and skips local actions");
            Find<TextBox>("Goal").Text="Mute speakers";
            Click("Prepare");
            Check(chat.Prompt.Text=="Mute speakers" && chat.History.Count==0 &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().StartsWith("Chat only"),
                "ordinary guided tasks use chat-only routing");
            chat.SwitchServer(null);
            chat.Options.Input="Raw prompt";
            dialog=chat.TaskGuideDialog();
            Click("Explain");
            Check(!Find<Button>("Prepare").IsEnabled && Find<Button>("Options")!=null,
                "task guide asks before switching away from raw prompts");
            Click("Cancel");
            chat.Options.Input="Chat";
            var projectId=chat.CreateWorkspace("Ongoing project");
            chat.Prompt.Text="Unsaved project edits";
            var path=new ProjectStore(prefs).FileFor(projectId);
            using (new FileStream(path+".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {
                dialog=chat.TaskGuideDialog();
                Click("Explain");
                Click("Prepare");
                Check(!chat.AssistDraft("Rewrite","A selected sentence") && chat.ActiveProject?.Id==projectId &&
                    chat.Prompt.Text=="Unsaved project edits","both draft helpers respect a failed project save");
                Click("Cancel");
            }
            Check(chat.SaveWorkspace(),"the original project can be saved after the other writer finishes");
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }
}
