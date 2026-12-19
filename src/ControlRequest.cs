using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ArcaneDesktop
{
    // A proposal for the inspector's explicit selection. The companion must still
    // check identity, availability and (for text) an empty field before dispatch.
    internal sealed class ControlRequest
    {
        internal ObservedControl Target {get;}
        internal bool? Checked {get;}
        internal string Text {get;}
        internal bool IsRead => !Checked.HasValue && Text==null;

        ControlRequest(ObservedControl target,bool? desired=null,string text=null)
        {
            Target=target;
            Checked=desired;
            Text=text;
        }

        const RegexOptions English=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        // Reserve instruction words in both data slots. A page label cannot extend
        // the grammar, even when the user refers to the selection as "it".
        const string Reserved=@"\b(?:it|to|still|and|or|then|also|but|before|after|if|unless|except|instead|while|"+
            @"only|just|do|dont|no|not|never|without|cancel|stop|ignore|look|read|touch|change|turn|set|toggle|"+
            @"click|press|type|enter|check|uncheck|send|submit|save|open|close|delete|run)\b";
        const string Sensitive=@"password|passcode|passphrase|one[ -]?time|cc-|credit[ -]?card|card[ -]?(?:number|no)|"+
            @"(?:security|verification)[ -]?code|(?:api|private|access)[ -]?key|credential|\b(?:pin|otp|cvv|cvc|ssn|token|secret)\b";

        static bool Plain(string value) => value.Length<=100 &&
            Regex.IsMatch(value,@"\A[A-Za-z0-9]+(?:[ -][A-Za-z0-9]+)*\z") &&
            !Regex.IsMatch(value,Reserved,English) && !Regex.IsMatch(value,Sensitive,English);

        static bool Same(string left,string right) => string.Equals(left,right,StringComparison.OrdinalIgnoreCase);
        static string Label(ObservedControl item) => Regex.Replace(item.Name.Trim(),@"\s+"," ");

        static bool Unique(ObservedControl selected,IReadOnlyList<ObservedControl> scene)
        {
            if (scene==null) return false;
            bool found=false;
            foreach (var item in scene) {
                if (item==null) return false;
                if (item==selected && !found) found=true;
                else if (item.Id==selected.Id || Same(Label(item),selected.Name)) return false;
            }
            return found;
        }

        static bool Available(ObservedControl item) =>
            item!=null && !item.Disabled && !item.Selected.HasValue && Plain(item.Name) &&
            Regex.IsMatch(item.Name,@"\A[A-Za-z]");

        internal static bool DraftSource(ObservedControl source,IReadOnlyList<ObservedControl> sources) =>
            Available(source) && source.Checked==null &&
            (source.Role=="text" || source.Role=="heading" || source.Role=="status") && Unique(source,sources);

        static bool DraftField(ObservedControl item) => item?.Role=="textbox" && item.Checked==null && Available(item);

        internal static IEnumerable<ObservedControl> DraftTargets(IReadOnlyList<ObservedControl> scene)
        {
            if (scene==null) yield break;
            // Count every row, including disabled controls and other roles, before filtering.
            var names=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var ids=new Dictionary<int,int>();
            foreach (var item in scene) {
                if (item==null) yield break;
                string label=Label(item);
                names.TryGetValue(label,out int byName);
                ids.TryGetValue(item.Id,out int byId);
                names[label]=byName+1;
                ids[item.Id]=byId+1;
            }
            foreach (var item in scene)
                if (DraftField(item) && ids[item.Id]==1 && names[item.Name]==1) yield return item;
        }

        // Browser text is only a value. It never enters the command grammar.
        internal static ControlRequest Draft(ObservedControl source,IReadOnlyList<ObservedControl> sources,
            ObservedControl target,IReadOnlyList<ObservedControl> targets)
        {
            if (!DraftSource(source,sources) || !DraftField(target) || !Unique(target,targets)) return null;
            return new ControlRequest(target,text:source.Name);
        }

        internal static ControlRequest Resolve(string text,ObservedControl selected,IReadOnlyList<ObservedControl> scene)
        {
            if (string.IsNullOrEmpty(text) || text.Length>220 || !Available(selected) || !Unique(selected,scene)) return null;

            if (selected.Role=="checkbox" && (selected.Checked=="true" || selected.Checked=="false")) {
                var query=Regex.Match(text,@"\Ais (.+?) (?:still )?(?:on|off)\??\z",English);
                if (query.Success && (Same(query.Groups[1].Value,"it") || Same(query.Groups[1].Value,selected.Name)))
                    return new ControlRequest(selected);

                var turn=Regex.Match(text,@"\Aturn (?:(?<state>on|off) (?<name>.+?)|it (?<state>on|off))\.?\z",English);
                if (turn.Success && (!turn.Groups["name"].Success || Same(turn.Groups["name"].Value,selected.Name)))
                    return new ControlRequest(selected,Same(turn.Groups["state"].Value,"on"));
            }
            if (selected.Role=="textbox" && selected.Checked==null) {
                var set=Regex.Match(text,@"\Aset (.+?) to (.+?)\.?\z",English);
                if (set.Success && Same(set.Groups[1].Value,selected.Name) && Plain(set.Groups[2].Value))
                    return new ControlRequest(selected,text:set.Groups[2].Value);
            }
            return null;
        }
    }
}
