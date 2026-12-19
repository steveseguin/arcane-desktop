using ArcaneDesktop;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

internal static partial class Smoke
{
    static async Task SuggestionReply(HttpListener listener,Task<HttpListenerContext> first,string question,string label)
    {
        string Chunk(object delta,string finish=null) => "data: "+Json.Write(new {
            id="preview",model="fixture",@object="chat.completion.chunk",
            choices=new[]{new {index=0,delta,finish_reason=finish}}
        })+"\n\n";
        foreach (string route in new[]{"GET /v1/models","GET /health","POST /v1/chat/completions"}) {
            var next=route=="GET /v1/models" ? first : listener.GetContextAsync();
            if (await Task.WhenAny(next,Task.Delay(5000))!=next) throw new TimeoutException("Missing "+route);
            var context=await next;
            var request=context.Request;
            using (var response=context.Response) {
                if (request.HttpMethod+" "+request.RawUrl!=route) throw new Exception("Expected "+route);
                string body;
                response.ContentType="application/json";
                if (route=="GET /v1/models") body=Json.Write(new {data=new[]{new {id="fixture"}}});
                else if (route=="GET /health") body=Json.Write(new {status="ready",model="fixture",arch="test",
                    max_context=4096,client_capabilities=new {chat=true,json_schema=true}});
                else {
                    string text;
                    using (var reader=new StreamReader(request.InputStream,Encoding.UTF8)) text=await reader.ReadToEndAsync();
                    var messages=(object[])Json.Get(Json.Read(text),"messages");
                    var data=Json.Map(Json.Read(Json.Str(messages[1],"content")));
                    var candidates=Json.Map(data["candidates"]);
                    Check(messages.Length==2 && data.Count==2 && Equals(data["request"],question) &&
                        candidates.Count==1 && Equals(candidates["a"],label) && !text.Contains("Notifications") &&
                        !text.Contains("Unsent draft"),"preview sends only the reviewed question and one listed label");
                    response.ContentType="text/event-stream";
                    body=Chunk(new {content=Json.Write(new {choice="a"})})+Chunk(new {},"stop")+"data: [DONE]\n\n";
                }
                var bytes=Encoding.UTF8.GetBytes(body);
                response.ContentLength64=bytes.Length;
                await response.OutputStream.WriteAsync(bytes,0,bytes.Length);
            }
        }
    }

    static async Task ObservationUi(string executable,bool browser)
    {
        var chat=FreshWindow();
        chat.ObserverProgram=executable;
        chat.Prompt.Text="Unsent draft";
        var dialog=chat.AppLibrary();
        Window fixture=null;
        T Find<T>(string name) where T:FrameworkElement => (T)LogicalTreeHelper.FindLogicalNode(dialog,name);
        void Click(string name) {
            dialog.UpdateLayout();
            var button=Find<Button>(name);
            if (button==null || !button.IsVisible || !button.IsEnabled) throw new Exception("Unavailable "+name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        try {
            dialog.ShowActivated=false;
            dialog.Opacity=0;
            dialog.Show();
            Click("OpenInspector");
            var windows=Find<ComboBox>("InspectWindows");
            var rows=Find<ListBox>("ControlRows");
            var status=Find<TextBlock>("ObservationStatus");
            var stop=Find<Button>("StopInspector");
            var setup=Find<Button>("ChooseObserver");
            async Task Wait(Func<bool> done) {
                var timer=Stopwatch.StartNew();
                while (!done() && timer.ElapsedMilliseconds<25000) await Task.Delay(25);
                if (!done()) throw new TimeoutException("Inspector still waiting. "+status.Text);
            }
            async Task Observe(string button) {
                Click(button);
                await Wait(()=>rows.IsEnabled || setup.IsVisible);
                if (!rows.IsVisible || !stop.IsVisible) throw new Exception(button+" failed. "+status.Text);
            }
            object Item(string label) => rows.Items.Cast<object>().SingleOrDefault(row=>row.ToString().EndsWith(label,StringComparison.Ordinal));

            var remember=new CheckBox {Content="Remember"};
            var other=new CheckBox {Content="Notifications"};
            bool input=false;
            int stateChanges=0;
            try {
                if (browser) {
                    await Observe("InspectBrowser");
                    Check(rows.Items.Count==0,"browser waits for an explicit read");
                    await Observe("ReadControls");
                } else {
                    // Use this STA's own UIA provider. Never enumerate other windows or send desktop input.
                    fixture=new Window {
                        Owner=dialog,Title="Observation fixture",ShowActivated=false,ShowInTaskbar=false,Opacity=0,
                        Width=240,Height=120,Content=new StackPanel {Margin=new Thickness(12),Children={remember,other}}
                    };
                    fixture.PreviewKeyDown+=(_,e)=>input=true;
                    fixture.PreviewMouseDown+=(_,e)=>input=true;
                    fixture.GotKeyboardFocus+=(_,e)=>input=true;
                    fixture.AddHandler(Button.ClickEvent,new RoutedEventHandler((_,e)=>input=true),true);
                    fixture.Show();
                    fixture.UpdateLayout();
                    fixture.AddHandler(CheckBox.CheckedEvent,new RoutedEventHandler((_,e)=>stateChanges++),true);
                    fixture.AddHandler(CheckBox.UncheckedEvent,new RoutedEventHandler((_,e)=>stateChanges++),true);
                    windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
                    windows.SelectedIndex=0;
                    await Observe("InspectWindow");
                }
                var original=Item(browser ? "Open a site in this tab" : "Remember");
                Check(original!=null && (browser ? original.ToString().StartsWith("heading") :
                    original.ToString().StartsWith("checkbox") && original.ToString().Contains(" unchecked")),
                    browser ? "read the offline browser introduction" : "read the fixture checkbox");
                rows.SelectedItem=original;
                if (!browser) remember.IsChecked=other.IsChecked=true;
                await Observe("ReadSelected");
                Check(rows.SelectedItem!=null && rows.SelectedItem!=original && status.Text.StartsWith("Selected item refreshed") &&
                    (browser ? rows.SelectedItem.ToString()==original.ToString() :
                     rows.SelectedItem.ToString().Contains(" checked") && Item("Notifications")?.ToString().Contains(" unchecked")==true),
                    "targeted reread updates only the selected row");
                var draft=Find<Expander>("ControlDraftPanel");
                if (browser) {
                    Check(draft!=null && draft.IsVisible,"the read-only browser offers draft review");
                    draft.IsExpanded=true;
                    // Offer only our own empty destination. The introductory heading
                    // contains an instruction and must fail before field discovery.
                    var field=new TextBox {Name="Address",Height=30,Margin=new Thickness(12)};
                    AutomationProperties.SetName(field,"Address");
                    fixture=new Window {
                        Owner=dialog,Title="Draft fixture",ShowActivated=false,ShowInTaskbar=false,
                        WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=240,Height=96,Content=field
                    };
                    fixture.PreviewKeyDown+=(_,e)=>input=true;
                    fixture.PreviewMouseDown+=(_,e)=>input=true;
                    fixture.GotKeyboardFocus+=(_,e)=>input=true;
                    field.TextChanged+=(_,e)=>input=true;
                    DataObject.AddPastingHandler(field,(_,e)=>{ input=true; e.CancelCommand(); });
                    DataObject.AddCopyingHandler(field,(_,e)=>{ input=true; e.CancelCommand(); });
                    fixture.Show();
                    fixture.UpdateLayout();
                    var destinations=Find<ComboBox>("DraftWindows");
                    destinations.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
                    destinations.SelectedIndex=0;
                    var fields=Find<ComboBox>("DraftFields");
                    var approve=Find<Button>("DraftApprove");
                    var note=Find<TextBlock>("DraftResult");
                    var source=rows.SelectedItem;
                    bool offered=approve.IsEnabled;
                    approve.IsEnabledChanged+=(_,e)=>offered|=approve.IsEnabled;
                    Click("DraftRead");
                    await Wait(()=>setup.IsVisible || rows.IsEnabled || fields.Items.Count>0);
                    Check(stop.IsVisible && rows.SelectedItem!=null && rows.SelectedItem!=source &&
                        rows.SelectedItem.ToString()==original.ToString(),"draft preparation rechecks the selected browser heading");
                    Check(note.Text.StartsWith("Choose a short") && fields.Items.Count==0 && destinations.Items.Count==0 &&
                        !Find<Button>("DraftReview").IsEnabled && !Find<Button>("DraftDiscard").IsEnabled &&
                        !offered && field.Text=="" && !input,
                        "an instruction heading is refused without offering approval or changing the Address field");
                } else {
                    Check(draft==null,"window inspection does not offer browser drafts");
                    var preview=Find<Expander>("ControlSuggestions");
                    var send=Find<Button>("PreviewSend");
                    var result=Find<TextBlock>("PreviewResult");
                    var address=Find<TextBox>("PreviewEndpoint");
                    var question=Find<TextBox>("PreviewQuestion");
                    var selected=rows.SelectedItem;
                    var label=selected.ToString();
                    using (var local=new HttpListener()) {
                        int port=FreePort();
                        string endpoint="http://127.0.0.1:"+port;
                        local.Prefixes.Add(endpoint+"/");
                        local.Start();
                        var first=local.GetContextAsync();
                        preview.IsExpanded=true;
                        address.Text=endpoint;
                        Find<TextBox>("PreviewModel").Text="fixture";
                        question.Text="Which setting remembers my choice?";
                        Check(!send.IsEnabled,"preview requires an explicitly added control");
                        Click("PreviewAdd");
                        var listed=((StackPanel)preview.Content).Children.OfType<TextBlock>().Single(t=>t.Text==label);
                        Check(send.IsEnabled && rows.IsEnabled && !first.IsCompleted,"adding a label sends nothing");
                        Click("PreviewAdd");
                        Check(result.Text.StartsWith("Choose a different") && listed.Text==label,"duplicate preview labels are rejected");
                        address.Text="http://0.0.0.0:"+port;
                        Click("PreviewSend");
                        Check(result.Text.StartsWith("Enter a local address") && rows.IsEnabled && !first.IsCompleted,
                            "a non-loopback address is rejected immediately before any preview traffic");
                        address.Text=endpoint;
                        Click("PreviewSend");
                        await SuggestionReply(local,first,question.Text,label);
                        await Wait(()=>rows.IsEnabled || setup.IsVisible);
                        Check(result.Text.StartsWith("Suggestion") && result.Text.Contains(label) &&
                            result.Text.EndsWith("No action taken.") && rows.SelectedItem==selected && stateChanges==2 && !input,
                            "the local suggestion rechecks the selected label without acting");
                        question.Text="Another question";
                        Check(result.Text=="" && send.IsEnabled,"editing the question invalidates the suggestion");
                        await Observe("ReadControls");
                        Check(!send.IsEnabled && listed.Text=="" && result.Text=="","refresh clears the preview list");
                    }
                    Check(Item("Notifications")?.ToString().Contains(" checked")==true && Item("Remember")?.ToString().Contains(" checked")==true,
                        "refresh reads both fixture changes");
                }
            } finally {
                if (stop.IsVisible) {
                    Click("StopInspector");
                    await Wait(()=>setup.IsVisible);
                }
            }
            Check(!stop.IsVisible && rows.Items.Count==0 && windows.Items.Count==0 && status.Text.StartsWith("Stopped."),
                "Stop releases the observer and clears labels and target choices");
            if (!browser) {
                var selected=new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title);
                windows.ItemsSource=new[]{selected};
                windows.SelectedIndex=0;
                fixture.Title="Changed target";
                Click("InspectWindow");
                Check(!stop.IsVisible && rows.Items.Count==0 && setup.IsVisible,
                    "a changed title requires a new selection before launch");
                fixture.Title=selected.ToString();
                await Observe("InspectWindow");
                Check(rows.Items.Count>0,"a fresh session can reopen an available target");
            }
            Click("AppsBack");
            Check(Find<Button>("OpenInspector")!=null && Find<ListBox>("ControlRows")==null && rows.Items.Count==0,
                "Back returns to Apps and clears a live view immediately");
            await chat.ObserverShutdown;
            if (!browser) {
                await chat.DraftPanelCheck();
                Click("OpenInspector");
                windows=Find<ComboBox>("InspectWindows");
                windows.ItemsSource=new[]{new WindowView(new WindowInteropHelper(fixture).Handle,fixture.Title)};
                windows.SelectedIndex=0;
                var pendingRows=Find<ListBox>("ControlRows");
                Click("InspectWindow");
                Click("AppsBack");
                await chat.ObserverShutdown;
                Check(pendingRows.Items.Count==0 && Find<Button>("OpenInspector")!=null,
                    "Back during startup revokes the pending read");
            }
            Check(!input && (browser || stateChanges==2 && remember.IsChecked==true && other.IsChecked==true) &&
                chat.Engine==null && chat.History.Count==0 && chat.Prompt.Text=="Unsent draft" &&
                ((Grid)chat.Window.FindName("VoiceOverlay")).Visibility==Visibility.Collapsed,
                "inspection leaves input, draft, voice and chat alone");
        } finally {
            fixture?.Close();
            dialog.Close();
            chat.Window.Close();
        }
    }
}
