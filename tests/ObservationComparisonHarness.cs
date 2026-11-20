using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using APIbridge;

internal static class ObservationComparisonHarness
{
    private static string Legacy(JObject value)
    {
        var copy = (JObject)value.DeepClone(); copy.Remove("last_effect");
        foreach (JObject window in (JArray)copy["windows"]["entries"]) window.Remove("focus_stamp");
        foreach (JObject action in (JArray)copy["actions"]) { action.Remove("screen_x"); action.Remove("screen_y"); }
        return copy.ToString(Formatting.None);
    }
    private static int Main()
    {
        var source = JObject.Parse(@"{'ready':true,'cash':100,'last_effect':null,
            'actions':[{'id':'a','screen_x':0.1,'screen_y':0.2,'reachable':true}],
            'windows':{'entries':[{'id':'w','focus_stamp':3,'sibling_index':0,'locked':false}]},
            'inventory':{'items':[{'count':2,'token':'t','shape':[1,0]}]},'text':'visible'}");
        Action<JObject>[] edits = {
            v => {}, v => v["last_effect"] = "new", v => v["actions"][0]["screen_x"] = .7,
            v => v["actions"][0]["screen_y"] = .9, v => v["windows"]["entries"][0]["focus_stamp"] = 9,
            v => v["cash"] = 99, v => v["actions"][0]["reachable"] = false,
            v => v["actions"][0]["id"] = "b", v => ((JArray)v["actions"]).Add(new JObject()),
            v => v["windows"]["entries"][0]["locked"] = true,
            v => v["windows"]["entries"][0]["sibling_index"] = 1,
            v => ((JArray)v["windows"]["entries"]).Clear(),
            v => v["inventory"]["items"][0]["count"] = 3,
            v => v["inventory"]["items"][0]["token"] = "new",
            v => v["inventory"]["items"][0]["shape"][0] = 0,
            v => v["text"] = "changed", v => v["text"] = null,
            v => v.Remove("text"), v => v["extra"] = false,
            v => v["inventory"]["items"][0]["screen_x"] = 7
        };
        int count = 0;
        foreach (var edit in edits)
        {
            var changed = (JObject)source.DeepClone(); edit(changed);
            bool expected = Legacy(source) == Legacy(changed);
            if (ObservationComparison.Equal(source, changed) != expected || ObservationComparison.Equal(changed, source) != expected)
                throw new Exception("Version comparison changed: " + count);
            count += 2;
        }
        Console.WriteLine("PASS " + count + " observation version assertions"); return 0;
    }
}
