using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace ArcaneDesktop
{
    // Connections are bookmarks. Never serialize an ArcaneServer, a request
    // or a copy of the dialog. The key belongs to one active connection.
    internal sealed class ConnectionProfile
    {
        internal readonly string Address, Model;
        internal readonly bool Compatible, Images, Keeper;
        internal string Mode => Compatible ? Images ? "Compatible + images" : "Compatible" : Keeper ? "ctxkeeper" : "Direct";
        static readonly Regex Unsafe = new Regex(
            @"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]|(?:sk-[\w-]{20,}|github_pat_|gh[pousr]_[\w]{20,}|bearer\s+|api[_-]?key=)",
            RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

        internal static string Normalize(string address,bool compatible)
        {
            if (string.IsNullOrWhiteSpace(address) || address.Length>1024 || Unsafe.IsMatch(address) ||
                !Uri.TryCreate(address.Trim(),UriKind.Absolute,out Uri uri) ||
                (uri.Scheme!="http" && uri.Scheme!="https") || uri.UserInfo.Length!=0 || uri.Query.Length!=0 ||
                uri.Fragment.Length!=0 || Unsafe.IsMatch(Uri.UnescapeDataString(uri.AbsoluteUri)) ||
                (!compatible && uri.AbsolutePath!="/")) throw new InvalidDataException();
            string root=uri.AbsoluteUri.TrimEnd('/');
            return compatible && !root.EndsWith("/v1",StringComparison.Ordinal) ? root+"/v1" : root;
        }

        internal ConnectionProfile(string address,string model,bool compatible=false,bool images=false,bool keeper=false)
        {
            if ((images && !compatible) || (keeper && compatible) || string.IsNullOrWhiteSpace(model) ||
                model.Length>512 || model!=model.Trim() || Unsafe.IsMatch(model)) throw new InvalidDataException();
            Address=Normalize(address,compatible);
            Model=model;
            Compatible=compatible;
            Images=images;
            Keeper=keeper;
        }

        internal bool Matches(string address,bool compatible,bool images,bool keeper) =>
            Compatible==compatible && Images==images && Keeper==keeper && Address==Normalize(address,compatible);

        internal bool Same(ConnectionProfile other) =>
            Address==other.Address && Model==other.Model && Compatible==other.Compatible && Images==other.Images && Keeper==other.Keeper;
    }

    internal sealed class ConnectionBook
    {
        const int Limit=16;
        readonly string path;
        byte[] previous;
        readonly List<ConnectionProfile> saved=new List<ConnectionProfile>();
        internal IReadOnlyList<ConnectionProfile> Saved => saved;

        byte[] Read()
        {
            try {
                using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if (file.Length==0 || file.Length>256*1024) throw new InvalidDataException();
                    int expected=(int)file.Length;
                    byte[] buffer=new byte[expected];
                    int offset=0;
                    while (offset<expected) {
                        int n=file.Read(buffer,offset,expected-offset);
                        if (n<=0) throw new InvalidDataException();
                        offset+=n;
                    }
                    return buffer;
                }
            } catch (FileNotFoundException) {
                return null;
            }
        }

        internal ConnectionBook(string path)
        {
            this.path=path;
            previous=Read();
            if (previous==null) return;
            var data=ProtectedData.Unprotect(previous,null,DataProtectionScope.CurrentUser);
            var root=Json.Read(Encoding.UTF8.GetString(data));
            if (!Equals(Json.Get(root,"version"),1) || !(Json.Get(root,"items") is object[] items) || items.Length>Limit)
                throw new InvalidDataException();
            foreach (var item in items) {
                if (!(Json.Get(item,"compatible") is bool compatible) || !(Json.Get(item,"images") is bool images) ||
                    !(Json.Get(item,"keeper") is bool keeper)) throw new InvalidDataException();
                var entry=new ConnectionProfile(Json.Str(item,"address"),Json.Str(item,"model"),compatible,images,keeper);
                if (saved.Any(entry.Same)) throw new InvalidDataException();
                saved.Add(entry);
            }
        }

        internal void Update(ConnectionProfile profile,bool forget=false)
        {
            var list=saved.Where(p=>!p.Same(profile)).ToList();
            if (!forget) list.Insert(0,profile);
            if (list.Count>Limit) throw new InvalidOperationException("Forget a saved connection to make room for another.");
            string full=Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            using (new FileStream(full+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose)) {
                byte[] disk=Read();
                if (previous==null ? disk!=null : disk==null || !disk.SequenceEqual(previous))
                    throw new InvalidOperationException("Saved connections changed. Reopen the connection panel.");
                if (list.Count==0) File.Delete(full);
                else PrivateFile.Write(full,new {
                    version=1,items=list.Select(p=>new {address=p.Address,model=p.Model,compatible=p.Compatible,images=p.Images,keeper=p.Keeper}).ToArray()
                });
                previous=Read();
                saved.Clear();
                saved.AddRange(list);
            }
        }
    }

    internal sealed partial class ChatWindow
    {
        const string OpenAiAddress="https://api.openai.com/v1";
        ConnectionBook connections;
        ComboBox connectionChoice;
        Button forgetConnection;
        CheckBox rememberConnection;
        TextBlock connectionNote;
        bool settingConnection;

        void InitializeProfiles()
        {
            var panel=Get<StackPanel>("Profiles");
            panel.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled"){Source=Field("Address")});
            var bar=new DockPanel();
            forgetConnection=ActionButton("Forget",ForgetConnection);
            DockPanel.SetDock(forgetConnection,Dock.Right);
            connectionChoice=new ComboBox { Padding=new Thickness(7,5,7,5),MinHeight=30 };
            bar.Children.Add(forgetConnection);
            bar.Children.Add(connectionChoice);
            rememberConnection=new CheckBox { Content="Remember address, model and mode on this PC",
                ToolTip="Only saved after a successful connection. API keys stay out of saved connections.",Margin=new Thickness(0,7,0,0) };
            connectionNote=new TextBlock { TextWrapping=TextWrapping.Wrap, FontSize=12, Foreground=Brush("Muted"),Margin=new Thickness(0,3,0,9) };
            panel.Children.Add(bar);
            panel.Children.Add(rememberConnection);
            panel.Children.Add(connectionNote);
            void Register(FrameworkElement element,string id,string name)
            {
                Window.RegisterName(id,element);
                AutomationProperties.SetAutomationId(element,id);
                AutomationProperties.SetName(element,name);
            }
            Register(connectionChoice,"ConnectionList","Saved servers and shortcuts");
            Register(forgetConnection,"ForgetConnection","Forget selected connection");
            Register(rememberConnection,"RememberConnection","Remember address, model and mode on this PC");
            Register(connectionNote,"ConnectionNote","Connection details");
            connectionChoice.SelectionChanged+=(_,e)=>{
                if (settingConnection || Busy) return;
                var choice=connectionChoice.SelectedItem as ComboBoxItem;
                if (choice==null) return;
                var profile=choice.Tag as ConnectionProfile;
                bool openAI=Equals(choice.Tag,OpenAiAddress);
                string address=profile?.Address ?? choice.Tag as string ?? "";
                SetConnection(address,profile?.Compatible ?? openAI,profile?.Images==true,profile?.Keeper==true);
                forgetConnection.Visibility=profile==null ? Visibility.Collapsed : Visibility.Visible;
                UpdateConnectionNote();
            };

            // Also handle accessibility toggles. The original handlers handle
            // mouse clicks and the switch between direct and proxy addresses.
            void Edited(object sender,RoutedEventArgs e)
            {
                if (settingConnection) return;
                settingConnection=true;
                try {
                    if (sender==Check("Compatible")) {
                        bool use=Check("Compatible").IsChecked==true;
                        Check("CompatibleVision").Visibility=use ? Visibility.Visible : Visibility.Collapsed;
                        Check("CompatibleVision").IsChecked=false;
                        if (use) Check("Keeper").IsChecked=false;
                    }
                    if (sender==Field("Address") || Check("Compatible").IsChecked!=true)
                        Check("CompatibleVision").IsChecked=false;
                    if (Check("Compatible").IsChecked==true) Check("Keeper").IsChecked=false;
                    connectionChoice.SelectedIndex=0;
                    forgetConnection.Visibility=Visibility.Collapsed;
                    rememberConnection.IsChecked=false;
                    Get<PasswordBox>("ServerKey").Clear();
                    ResetServerModels();
                    UpdateConnectionNote();
                } finally { settingConnection=false; }
            }
            Field("Address").TextChanged+=Edited;
            foreach (string name in new[]{"Compatible","CompatibleVision","Keeper"}) {
                Check(name).Checked+=Edited;
                Check(name).Unchecked+=Edited;
            }
            Get<PasswordBox>("ServerKey").PasswordChanged+=(_,e)=>{
                if (!Busy && !settingConnection && Get<ComboBox>("ServerModel").ItemsSource!=null) ResetServerModels();
            };
        }

        void UpdateConnectionNote()
        {
            bool openAI=Field("Address").Text.Trim().TrimEnd('/')==OpenAiAddress;
            rememberConnection.Content=(connectionChoice.SelectedItem as ComboBoxItem)?.Tag is ConnectionProfile ?
                "Remember a different model as a new connection" : "Remember address, model and mode on this PC";
            AutomationProperties.SetName(rememberConnection,(string)rememberConnection.Content);
            connectionNote.Text=connections==null ? "Couldn\u2019t load saved connections. You can still connect manually." :
                openAI ? "Messages go to OpenAI and may incur charges. Enter your key each time." :
                "API keys last only for this connection.";
        }

        void SetConnection(string address,bool compatible,bool images,bool keeper)
        {
            settingConnection=true;
            try {
                rememberConnection.IsChecked=false;
                Get<PasswordBox>("ServerKey").Clear();
                Field("Address").Text=address;
                Check("Compatible").IsChecked=compatible;
                Check("CompatibleVision").Visibility=compatible ? Visibility.Visible : Visibility.Collapsed;
                Check("CompatibleVision").IsChecked=images;
                Check("Keeper").IsChecked=keeper;
                Get<Expander>("ConnectionDetails").IsExpanded=compatible || keeper;
                ResetServerModels();
            } finally { settingConnection=false; }
        }

        internal void ShowProfiles()
        {
            settingConnection=true;
            try {
                try { connections=new ConnectionBook(Path.ChangeExtension(settings.HistoryPath,".connections")); }
                catch (Exception) { connections=null; }
                Get<PasswordBox>("ServerKey").Clear();
                rememberConnection.IsEnabled=connections!=null;
                rememberConnection.IsChecked=false;
                forgetConnection.Visibility=Visibility.Collapsed;
                connectionChoice.Items.Clear();
                void Add(string label,object target)
                {
                    var item=new ComboBoxItem { Content=label,ToolTip=label,Tag=target,MaxWidth=414 };
                    connectionChoice.Items.Add(item);
                }
                Add("Saved connections and shortcuts",null);
                if (connections!=null) foreach (var profile in connections.Saved)
                    Add(profile.Address+" \u00B7 "+profile.Model+" \u00B7 "+profile.Mode,profile);
                Add("OpenAI \u00B7 api.openai.com",OpenAiAddress);
                Add("llama.cpp \u00B7 127.0.0.1:11434","http://127.0.0.1:11434");
                Add("Arcane \u00B7 127.0.0.1:8001","http://127.0.0.1:8001");
                connectionChoice.SelectedIndex=0;
                UpdateConnectionNote();
            } finally { settingConnection=false; }
        }

        void ForgetConnection()
        {
            if (Busy || !((connectionChoice.SelectedItem as ComboBoxItem)?.Tag is ConnectionProfile profile)) return;
            try {
                connections.Update(profile,true);
                SetConnection("",false,false,false);
                ShowProfiles();
                connectionNote.Text="Forgot that connection on this PC.";
            } catch (Exception) {
                Label("ConnectError").Text="Couldn\u2019t forget this connection. Reopen the panel and try again.";
            }
        }

        internal string PreferredModel(string[] models)
        {
            var profile=(connectionChoice.SelectedItem as ComboBoxItem)?.Tag as ConnectionProfile;
            if (profile!=null && profile.Matches(Field("Address").Text,Check("Compatible").IsChecked==true,
                Check("CompatibleVision").IsChecked==true,Check("Keeper").IsChecked==true)) {
                if (models.Contains(profile.Model,StringComparer.Ordinal)) return profile.Model;
                connectionNote.Text="The saved model is unavailable. Check the new choice before connecting.";
            }
            return models.FirstOrDefault();
        }

        // A saved endpoint can come back with a single different model. In
        // that case show the same picker and require an explicit second click.
        bool ReviewReplacement(string model) =>
            (connectionChoice.SelectedItem as ComboBoxItem)?.Tag is ConnectionProfile profile &&
            profile.Model!=model && profile.Matches(Field("Address").Text,Check("Compatible").IsChecked==true,
                Check("CompatibleVision").IsChecked==true,Check("Keeper").IsChecked==true);

        internal void RememberConnection(ArcaneServer next)
        {
            if (rememberConnection.IsChecked!=true || connections==null) return;
            try {
                string address=next.Address+(next.Compatible ? "/v1" : "");
                var profile=new ConnectionProfile(address,next.Model,next.Compatible,next.Compatible && next.Caps.Images,next.Keeper);
                string key=Get<PasswordBox>("ServerKey").Password;
                if (key.Length!=0 && (address.Contains(key) || profile.Model.Contains(key) ||
                    Uri.UnescapeDataString(address).Contains(key) || Uri.UnescapeDataString(profile.Model).Contains(key)))
                    throw new InvalidDataException();
                if (!profile.Matches(Field("Address").Text,Check("Compatible").IsChecked==true,
                    Check("CompatibleVision").IsChecked==true,Check("Keeper").IsChecked==true)) throw new InvalidDataException();
                connections.Update(profile);
            } catch (Exception e) {
                // RestoreChat clears the previous banner while switching.
                string detail=e is InvalidOperationException ? e.Message : "Check the address and model, then reopen the panel.";
                Window.Dispatcher.InvokeAsync(()=>{
                    if (!closing && server==next) Notice("Connected, but couldn\u2019t remember the connection. "+detail);
                });
            }
        }
    }
}
