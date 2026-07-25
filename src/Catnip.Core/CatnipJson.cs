using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace Catnip.Core
{
    public static class CatnipJson
    {
        /// <summary>
        /// Nesting cap for every document this assembly reads.
        /// <para>
        /// DO NOT REMOVE AS REDUNDANT. Newtonsoft 13.0.1+ already defaults MaxDepth to 64, so on
        /// the .NET builds in this repo the setting changes nothing. Catnip.Core is netstandard2.0
        /// and also loads into the Unity editor and MelonLoader, where the Newtonsoft assembly is
        /// supplied by the HOST and may predate that change -- older versions default to unlimited
        /// depth. SidecarField.Value is an arbitrary attacker-controlled JToken from a downloaded
        /// .catmod, and unbounded recursion while parsing it raises StackOverflowException, which
        /// cannot be caught and takes the game process down on the headset. Unreachable on one
        /// runtime, load-bearing on another -- the same argument as TryReadBoundedText.
        /// </para>
        /// </summary>
        public const int MaxDepth = 64;

        public static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            MaxDepth = MaxDepth,
            Converters = { new StringEnumConverter(new CamelCaseNamingStrategy()) },
        };

        public static string Serialize(object value)
        {
            return JsonConvert.SerializeObject(value, Settings);
        }

        public static T Deserialize<T>(string json)
        {
            return JsonConvert.DeserializeObject<T>(json, Settings);
        }
    }
}
