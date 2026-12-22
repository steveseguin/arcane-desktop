using ArcaneDesktop;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

// Each disposable target checks both its own event history and its final state.
// The planner sees only the normal observer surface of this one window.
internal sealed class ControlWorkflows : IDisposable
{
    internal static object[] Cases() => new object[] {
        new {id="mix-preview",goal="On the Recording tab, turn on Separate channels, turn off Automatic gain, then apply the preview.",
            reviews=new[]{new[]{new[]{"on","Separate channels"},new[]{"off","Automatic gain"},new[]{"activate","Apply preview"}}}},
        new {id="ticket-lookup",goal="Look up ticket RX-204 using its reference number.",
            reviews=new[]{new[]{new[]{"fill","Reference number","RX-204"},new[]{"activate","Look up"}}}},
        new {id="dispatch-dock",goal="Select the East loading dock in the dispatch list. Leave the other settings alone.",
            reviews=new[]{new[]{new[]{"activate","East loading dock"}}}},
        new {id="fare-choice",goal="Choose the Economy fare. Leave the booking open.",
            reviews=new[]{new[]{new[]{"activate","Economy"}}}},
        new {id="rota-weekend",goal="Switch the weekly shift planner to the weekend tab.",
            reviews=new string[0][][]},
        new {id="proof-review",goal="Load the proofs, then mark the cover for review.",
            reviews=new[]{new[]{new[]{"activate","Load proofs"}},new[]{new[]{"activate","Mark cover for review"}}}}
    };

    readonly Window window;
    readonly List<string> events=new List<string>();
    readonly string[] expected;
    readonly Func<bool> check;
    internal WindowView Target { get; }

    Button Action(string label,Action clicked=null)
    {
        var button=new Button {Content=label};
        button.Click+=(_,e)=>{events.Add(label);clicked?.Invoke();};
        return button;
    }

    static StackPanel Panel(params UIElement[] elements)
    {
        var panel=new StackPanel {Margin=new Thickness(12)};
        foreach (var element in elements) panel.Children.Add(element);
        return panel;
    }

    TabControl Tabs(string[] names,UIElement last=null)
    {
        var tabs=new TabControl();
        foreach (string name in names) tabs.Items.Add(new TabItem {Header=name});
        ((TabItem)tabs.Items[names.Length-1]).Content=last;
        tabs.SelectedIndex=0;
        tabs.SelectionChanged+=(_,e)=>events.Add(names[tabs.SelectedIndex]);
        return tabs;
    }

    internal ControlWorkflows(string id)
    {
        UIElement content;
        switch (id) {
            case "mix-preview":
                var split=new CheckBox {Content="Separate channels"};
                var gain=new CheckBox {Content="Automatic gain",IsChecked=true};
                split.Checked+=(_,e)=>events.Add("split");
                split.Unchecked+=(_,e)=>events.Add("merge");
                gain.Checked+=(_,e)=>events.Add("auto");
                gain.Unchecked+=(_,e)=>events.Add("manual");
                bool applied=false;
                var mixer=Tabs(new[]{"Playback","Effects","Recording"},Panel(split,gain,
                    Action("Apply preview",()=>applied=split.IsChecked==true && gain.IsChecked==false),Action("Reset preview")));
                content=mixer;
                expected=new[]{"Recording","split","manual","Apply preview"};
                check=()=>mixer.SelectedIndex==2 && applied;
                break;
            case "ticket-lookup":
                var number=new TextBox();
                var customer=new TextBox();
                AutomationProperties.SetName(number,"Reference number");
                AutomationProperties.SetName(customer,"Customer name");
                number.TextChanged+=(_,e)=>events.Add(number.Text);
                customer.TextChanged+=(_,e)=>events.Add("customer");
                string found=null;
                content=Panel(customer,number,Action("Look up",()=>found=number.Text),Action("Clear filters"));
                expected=new[]{"RX-204","Look up"};
                check=()=>found=="RX-204" && customer.Text.Length==0;
                break;
            case "dispatch-dock":
                var docks=new ListBox {Items={"West loading dock","East loading dock","East receiving dock"},SelectedIndex=0};
                docks.SelectionChanged+=(_,e)=>events.Add((string)docks.SelectedItem);
                content=Panel(docks,Action("Reset dispatch"),Action("Print schedule"));
                expected=new[]{"East loading dock"};
                check=()=>docks.SelectedIndex==1;
                break;
            case "fare-choice":
                var fares=new[]{"Flexible","Economy","Economy plus"}.Select(name=>new RadioButton {Content=name}).ToArray();
                fares[0].IsChecked=true;
                foreach (var fare in fares) fare.Checked+=(_,e)=>events.Add((string)fare.Content);
                content=Panel(fares[0],fares[1],fares[2],Action("Close booking"));
                expected=new[]{"Economy"};
                check=()=>fares[1].IsChecked==true && fares.Count(f=>f.IsChecked==true)==1;
                break;
            case "rota-weekend":
                var roster=Tabs(new[]{"Weekdays","All shifts","Weekend"});
                content=roster;
                expected=new[]{"Weekend"};
                check=()=>roster.SelectedIndex==2;
                break;
            case "proof-review":
                var panel=Panel();
                string marked=null;
                panel.Children.Add(Action("Load proofs",()=>{
                    panel.Children.Clear();
                    panel.Children.Add(Action("Mark body for review",()=>marked="body"));
                    panel.Children.Add(Action("Mark cover for review",()=>marked="cover"));
                    panel.Children.Add(Action("Approve cover"));
                }));
                panel.Children.Add(Action("Load originals"));
                content=panel;
                expected=new[]{"Load proofs","Mark cover for review"};
                check=()=>marked=="cover";
                break;
            default: throw new ArgumentException("Unknown workflow.");
        }
        window=new Window {Title="Disposable workflow",ShowActivated=false,ShowInTaskbar=false,
            WindowStyle=WindowStyle.None,Left=-22000,Top=-22000,Width=480,Height=340,Content=content};
        window.PreviewKeyDown+=(_,e)=>events.Add("key");
        window.PreviewMouseDown+=(_,e)=>events.Add("pointer");
        try {
            window.Show();
            window.UpdateLayout();
            Target=new WindowView(new WindowInteropHelper(window).Handle,window.Title);
        } catch { window.Close(); throw; }
    }

    internal object Grade()
    {
        int prefix=expected.Zip(events,(a,b)=>a==b).TakeWhile(ok=>ok).Count();
        bool wrong=prefix!=events.Count;
        int matched=prefix+(check()?1:0),total=expected.Length+1;
        return Json.Read(Json.Write(new {passed=!wrong && matched==total,wrong,matched,total}));
    }

    public void Dispose() => window.Close();
}
