using ArcaneDesktop;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

internal static partial class Smoke
{
    static void ConnectionTests()
    {
        var dir=Directory.CreateDirectory(Path.GetFullPath("build/connections-"+Guid.NewGuid())).FullName;
        var prefs=new Preferences(Path.Combine(dir,"settings.txt"),@"Software\ArcaneDesktopTest-"+Guid.NewGuid());
        var path=Path.ChangeExtension(prefs.HistoryPath,".connections");
        var chat=new ChatWindow(prefs);
        T Control<T>(string id) where T:FrameworkElement => (T)chat.Window.FindName(id);
        var picker=Control<ComboBox>("ConnectionList");
        var remember=Control<CheckBox>("RememberConnection");
        var forget=Control<Button>("ForgetConnection");
        var models=Control<ComboBox>("ServerModel");
        var key=Control<PasswordBox>("ServerKey");
        var address=Control<TextBox>("Address");
        var compatible=Control<CheckBox>("Compatible");
        var vision=Control<CheckBox>("CompatibleVision");
        var keeper=Control<CheckBox>("Keeper");
        var options=Control<Expander>("ConnectionDetails");
        string[] ids={"small","Luna","luna"};
        void Select(string start) => picker.SelectedItem=picker.Items.Cast<ComboBoxItem>()
            .Single(item=>item.Content.ToString().StartsWith(start,StringComparison.Ordinal));
        bool Rejected(Action action) {
            try { action(); } catch (InvalidDataException) { return true; }
            catch (InvalidOperationException) { return true; }
            return false;
        }

        try {
            chat.ShowProfiles();
            Check(picker.SelectedIndex==0 && !File.Exists(path) && remember.IsChecked==false && chat.server==null,
                "server shortcuts are opt-in and opening the panel writes and connects nothing");
            key.Password="temporary";
            models.ItemsSource=ids;
            Select("OpenAI");
            Check(address.Text=="https://api.openai.com/v1" && compatible.IsChecked==true && keeper.IsChecked==false &&
                options.IsExpanded && key.Password=="" && models.ItemsSource==null && chat.server==null,
                "OpenAI shortcut sets the compatible endpoint and clears previous credentials and model choices");
            key.Password="temporary";
            Select("llama.cpp");
            Check(address.Text=="http://127.0.0.1:11434" && compatible.IsChecked==false && keeper.IsChecked==false &&
                key.Password=="" && !options.IsExpanded && chat.server==null,"llama.cpp shortcut uses native discovery without connecting");
            Select("OpenAI");
            key.Password="temporary";
            models.ItemsSource=ids;
            vision.IsChecked=true;
            Check(key.Password=="" && models.ItemsSource==null && picker.SelectedIndex==0,
                "accessibility toggles reset credentials, selected connection and model list");

            const string destination="https://example.test/proxy/v1";
            address.Text=destination;
            Check(vision.IsChecked==false,"a new endpoint does not inherit another model’s image capability");
            vision.IsChecked=true;
            string dummy="session-"+Guid.NewGuid().ToString("N");
            key.Password=dummy;
            using (var api=new ArcaneServer(destination,compatible:true,key:dummy,images:true){ Model="luna" }) {
                chat.RememberConnection(api);
                Check(!File.Exists(path),"successful connection with Remember off leaves no saved address or model");
                remember.IsChecked=true;
                chat.RememberConnection(api);
                var first=File.ReadAllBytes(path);
                var entry=new ConnectionBook(path).Saved.Single();
                string json=Json.Write(PrivateFile.Read(path));
                Check(!Encoding.UTF8.GetString(first).Contains("example.test") && json.Contains("example.test") &&
                    !json.Contains(dummy) && entry.Images && entry.Compatible && !entry.Keeper &&
                    entry.Address==destination && entry.Model=="luna","remember only the selected endpoint, mode and model under Windows account protection");
                api.Model=dummy;
                chat.RememberConnection(api);
                api.Model=dummy.Replace("session-","session%2D");
                chat.RememberConnection(api);
                Check(first.SequenceEqual(File.ReadAllBytes(path)),"a server cannot persist a model ID that repeats the session key");
            }
            chat.ShowProfiles();
            key.Password="temporary";
            models.ItemsSource=ids;
            Select(destination);
            Check(key.Password=="" && models.ItemsSource==null && compatible.IsChecked==true && vision.IsChecked==true &&
                forget.Visibility==Visibility.Visible && remember.IsChecked==false && chat.PreferredModel(ids)=="luna" &&
                chat.PreferredModel(new[]{"small","Luna"})=="small","saved connections reapply settings and preselect exact available IDs only");
            key.Password="temporary";
            models.ItemsSource=ids;
            remember.IsChecked=true;
            address.Text="https://other.example.test";
            Check(key.Password=="" && models.ItemsSource==null && forget.Visibility==Visibility.Collapsed &&
                picker.SelectedIndex==0 && remember.IsChecked==false && chat.PreferredModel(ids)=="small",
                "editing the address drops the old model preference, opt-in and credentials");
            Select(destination);
            models.ItemsSource=ids;
            key.Password="other";
            Check(models.ItemsSource==null,"changing a key invalidates models discovered for the previous identity");
            forget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!File.Exists(path) && key.Password=="" && address.Text=="" && chat.server==null,
                "forget removes the final private file, pending key and destination without sending anything");

            var a=new ConnectionBook(path);
            var b=new ConnectionBook(path);
            var direct=new ConnectionProfile("http://127.0.0.1:8001/","base+ctx");
            var proxy=new ConnectionProfile("http://127.0.0.1:18200","base",keeper:true);
            a.Update(direct);
            Check(Rejected(()=>b.Update(proxy)) && new ConnectionBook(path).Saved.Single().Same(direct),
                "another window cannot overwrite a newer bookmark");
            var c=new ConnectionBook(path);
            a.Update(direct,true);
            Check(Rejected(()=>c.Update(proxy)) && !File.Exists(path),"stale windows cannot recreate forgotten connections");
            a.Update(proxy);
            a.Update(proxy);
            chat.ShowProfiles();
            Select(proxy.Address);
            Check(new ConnectionBook(path).Saved.Count==1 && keeper.IsChecked==true &&
                compatible.IsChecked==false && vision.IsChecked==false && chat.PreferredModel(new[]{"text","base"})=="base",
                "remembering the same proxy twice keeps one entry and restores standalone ctxkeeper mode");
            Check(Rejected(()=>new ConnectionProfile("https://user@example.test","model")) &&
                Rejected(()=>new ConnectionProfile("https://example.test/secret?key=abc","model",true)) &&
                Rejected(()=>new ConnectionProfile("https://example.test","model\nother")) &&
                Rejected(()=>new ConnectionProfile("https://example.test","model",images:true)) &&
                Rejected(()=>new ConnectionProfile("https://example.test","model",compatible:true,keeper:true)),
                "saved connections refuse embedded credentials, misleading model names and inconsistent modes");

            var broken=new byte[]{1,2,3,4};
            File.WriteAllBytes(path,broken);
            chat.ShowProfiles();
            Select("Arcane");
            Check(remember.IsEnabled==false && address.Text=="http://127.0.0.1:8001" && broken.SequenceEqual(File.ReadAllBytes(path)),
                "an unreadable connection file stays intact while manual connections remain available");
        } finally {
            chat.Window.Close();
            Directory.Delete(dir,true);
        }
    }
}
