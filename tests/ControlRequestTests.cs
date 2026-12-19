using ArcaneDesktop;
using System;
using System.Collections.Generic;

internal static class ControlRequestTests
{
    static ObservedControl Node(string name,string role="checkbox",object state=null,int id=1,bool disabled=false)
    {
        var data=new Dictionary<string,object>{{"id",id},{"name",name},{"role",role},{"disabled",disabled}};
        if (state!=null) data.Add("checked",state);
        return new ObservedControl(data);
    }

    internal static void Run()
    {
        var box=Node("Live captions",state:false,id:37);
        var field=Node("Workspace name","textbox",id:92);
        var scene=new[]{field,box};
        ControlRequest Resolve(string text,ObservedControl item) => ControlRequest.Resolve(text,item,scene);
        void Check(bool valid,string message) {
            if (!valid) throw new Exception("Control request failed: "+message);
        }
        void Reject(string text,ObservedControl item,params ObservedControl[] nodes) {
            Check(ControlRequest.Resolve(text,item,nodes.Length==0 ? new[]{item} : nodes)==null,"unexpected proposal for "+text);
        }

        var on=Resolve("Turn on Live captions",box);
        Check(on!=null && on.Target==box && !on.IsRead && on.Checked==true && on.Text==null,"named checkbox");
        Check(Resolve("turn it OFF.",box)?.Checked==false && Resolve("Turn off live CAPTIONS",box)?.Checked==false,
            "absolute state even if already off");
        foreach (var text in new[]{"Is it still on?","Is it on","Is Live captions off?"}) {
            var read=Resolve(text,box);
            Check(read!=null && read.Target==box && read.IsRead && read.Checked==null && read.Text==null,"read-only question");
        }
        foreach (var value in new[]{"Studio","Studio-2 North",new string('A',100)}) {
            var edit=Resolve("Set workspace NAME to "+value,field);
            Check(edit!=null && edit.Target==field && !edit.IsRead && edit.Checked==null && edit.Text==value,"literal textbox value");
        }

        foreach (var text in new[]{
            null,"","Turn on","Turn on 37","Turn on the second checkbox","Turn on captions","Turn on Live captions?",
            "Don't touch the computer","Do not turn it on","Only look and turn it on","Turn it on then turn it off",
            "Turn it on\n","Turn it off, no wait","Is it still on? Turn it off","please click it","Open a site",
            "Set Live captions to On","Turn on Workspace name"
        }) Reject(text,box);
        foreach (var value in new[]{
            ""," Studio","Studio ","Studio  Two","Studio--Two","Studio\n","Café","A\u200bB","Studio?",
            new string('A',101),"Studio and send","Studio then click OK","Studio to Preview","Studio no changes",
            "Studio only look","Studio but do not touch","Studio cancel","Studio or Work","Studio; submit"
        }) Reject("Set Workspace name to "+value,field);
        Reject("Turn it on",field);
        Reject("Is it still on?",field);
        Reject("Set it to Studio",field);
        Reject("Set Workspace name to Studio",Node("Workspace name","textbox",disabled:true));
        Reject("Set Workspace name to Studio",Node("Workspace name","textbox",false));
        foreach (var name in new[]{"Password","Private key","One-time code","PIN","API key","Security code","Token","CC-exp"})
            Reject("Set "+name+" to Studio",Node(name,"textbox"));

        foreach (var name in new[]{"","37","Live\ncaptions","Live.*","Live captions and submit","Only look","Turn it on"}) {
            var item=Node(name,state:false);
            Reject("Turn it on",item);
            Reject("Turn on "+name,item);
        }
        Reject("Turn it on",null);
        Reject("Turn it on",Node("Remember",state:false,disabled:true));
        Reject("Turn it on",Node("Remember","button",false));
        Reject("Turn it on",Node("Remember"));
        Reject("Turn it on",Node("Remember",state:"mixed"));
        Reject("Turn it on",box,field);
        Reject("Turn it on",box,Node("Live captions",state:false,id:37));
        Reject("Turn it on",box,box,Node("Other",state:true,id:37));
        Reject("Turn it on",box,box,Node("LIVE  CAPTIONS",state:false));
        Reject("Is it still on?",box,box,box);
        Reject("Set Workspace name to Studio",field,field,Node("workspace name","textbox",disabled:true));
        Console.WriteLine("PASS selected control requests, state questions, ambiguity and abstention");
    }
}
