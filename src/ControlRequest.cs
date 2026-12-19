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

        static bool Unique(ObservedControl selected,IReadOnlyList<ObservedControl> scene)
        {
            bool found=false;
            foreach (var item in scene) {
                if (item==null) return false;
                if (item==selected && !found) found=true;
                else if (item.Id==selected.Id || Same(Regex.Replace(item.Name.Trim(),@"\s+"," "),selected.Name)) return false;
            }
            return found;
        }

        internal static ControlRequest Resolve(string text,ObservedControl selected,IReadOnlyList<ObservedControl> scene)
        {
            if (string.IsNullOrEmpty(text) || text.Length>220 || selected==null || scene==null ||
                selected.Disabled || selected.Selected.HasValue || !Plain(selected.Name) ||
                !Regex.IsMatch(selected.Name,@"\A[A-Za-z]") || !Unique(selected,scene)) return null;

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
