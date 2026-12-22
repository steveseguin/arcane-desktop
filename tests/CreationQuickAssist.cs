using ArcaneDesktop;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static void QuickAssistTests()
    {
        Check(SelectedText.Problem("")!=null && SelectedText.Problem(" \r\n")!=null &&
            SelectedText.Problem("Résumé\tひらがな\r\n🌱")==null &&
            SelectedText.Problem("bad\0paste")!=null && SelectedText.Problem("\ud800")!=null &&
            SelectedText.Problem("hidden\u202eorder")!=null && SelectedText.Problem(new string('a',SelectedText.Limit))==null &&
            SelectedText.Problem(new string('b',SelectedText.Limit+1))!=null,
            "selected text accepts multilingual passages and declines hidden controls, incomplete Unicode and oversized inputs");
        Check(SelectedText.Read(IntPtr.Zero).GetAwaiter().GetResult()==null,"missing external selection opens an empty review");
        string dir=Directory.CreateDirectory(Path.GetFullPath("build/assist-test-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneNoInstallTest"){CreationsRoot=Path.Combine(dir,"files")};
        var chat=new ChatWindow(prefs);
        try {
            var option=new ServiceOptions();
            Check(!option.GlobalAssist,"selected text shortcut is opt-in");
            Check(!option.GlobalNavigate,"current window shortcut is opt-in");
            option.GlobalNavigate=true;
            option.GlobalAssist=true;
            option.Save(prefs.ServicePath);
            var saved=ServiceOptions.Read(prefs.ServicePath);
            Check(saved.GlobalNavigate && saved.GlobalAssist && !saved.GlobalCompanion,"selection shortcut saves independently from companion");
            var previous=chat.History;
            chat.ChooseFormat(".html");
            chat.Prompt.Text="Existing draft";
            chat.Prompt.Select(2,4);
            Window dialog=chat.QuickAssistDialog(null,true);
            T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,"Assist"+name);
            void Click(string name) => Find<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(Find<TextBox>("Text").Text=="" && !Find<Button>("Prepare").IsEnabled,"unsupported selection waits for a manual paste");
            Click("Cancel");
            Check(chat.History==previous && chat.Prompt.Text=="Existing draft","cancel keeps the existing draft");
            dialog=chat.QuickAssistDialog("Mute speakers\r\nMake a game",true);
            var picker=Find<ComboBox>("Task");
            var task=Find<TextBox>("Request");
            picker.SelectedIndex=2;
            task.Text="Translate into French.";
            picker.SelectedIndex=4;
            Check(!Find<Button>("Prepare").IsEnabled,"custom instructions cannot be blank");
            picker.SelectedIndex=2;
            Check(task.Text=="Translate into French." && Find<Button>("Prepare").IsEnabled,
                "switching tasks preserves an edited translation request");
            Snapshot(dialog,"assist-review",490,490);
            Click("Prepare");
            Check(chat.History!=previous && chat.History.Count==0 && chat.Prompt.Text.StartsWith("Translate into French.") &&
                chat.Prompt.Text.Replace("\r","").Contains("> Mute speakers\n> Make a game") &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().StartsWith("Chat only") &&
                !Directory.Exists(prefs.CreationsRoot),"prepare stages a new chat-only draft before model selection without running any commands");
            chat.SelectChat(previous);
            Check(chat.Prompt.Text=="Existing draft" && chat.Prompt.SelectionStart==2 && chat.Prompt.SelectionLength==4 &&
                ((Button)chat.Window.FindName("Make")).Content.ToString().Contains("Web app"),
                "prior text, cursor selection and requested format survive selection assistance");
            dialog=chat.QuickAssistDialog("Private selection",true);
            chat.SwitchServer(new ArcaneServer("http://127.0.0.1:7654"){Model="Test model"});
            Click("Prepare");
            Check(!Find<Button>("Prepare").IsEnabled && !chat.Prompt.Text.Contains("Private selection"),
                "a stale review cannot stage local text for a new server");
            Click("Cancel");
            chat.SwitchServer(null);
            chat.Options.Input="Raw prompt";
            Check(!chat.AssistDraft("Explain","hello") && chat.History==previous,"selection assistance skips raw input mode");
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }
}
