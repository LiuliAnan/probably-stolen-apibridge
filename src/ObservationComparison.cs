using Newtonsoft.Json.Linq;

namespace APIbridge
{
    internal static class ObservationComparison
    {
        // Match the existing version semantics without cloning/serializing the inventory.
        internal static bool Equal(JToken left, JToken right, string path = "")
        {
            if (left == null || right == null) return left == right;
            if (left.Type != right.Type) return false;
            if (left is JObject obj && right is JObject other)
            {
                int count = 0, otherCount = 0;
                foreach (var property in obj.Properties())
                {
                    if (Ignored(path, property.Name)) continue;
                    count++;
                    string child = path == "" ? property.Name : path + "." + property.Name;
                    if (!Equal(property.Value, other[property.Name], child)) return false;
                }
                foreach (var property in other.Properties()) if (!Ignored(path, property.Name)) otherCount++;
                return count == otherCount;
            }
            if ((path == "actions" || path == "windows.entries") && left is JArray array && right is JArray otherArray)
            {
                if (array.Count != otherArray.Count) return false;
                for (int i = 0; i < array.Count; i++) if (!Equal(array[i], otherArray[i], path + "[]")) return false;
                return true;
            }
            return JToken.DeepEquals(left, right);
        }
        private static bool Ignored(string path, string key)
        {
            return (path == "" && key == "last_effect") || (path == "windows.entries[]" && key == "focus_stamp") ||
                (path == "actions[]" && (key == "screen_x" || key == "screen_y"));
        }
    }
}
