using System;
using Newtonsoft.Json.Linq;

namespace ProbablyStolenMcpBridge
{
    /// <summary>The prototype's two read-only tools: their definitions, and how arguments become a bridge request.</summary>
    internal static class McpTools
    {
        public const string Definitions = @"[
  {
    ""name"": ""get_live_shop"",
    ""title"": ""Read the live Probably Stolen shop"",
    ""description"": ""Read the running game: whether it is at the main menu (atMainMenu), and in a shop the day, credits, dialogue, choices, customer and offers."",
    ""inputSchema"": { ""type"": ""object"", ""properties"": {}, ""additionalProperties"": false },
    ""annotations"": { ""readOnlyHint"": true, ""openWorldHint"": false }
  },
  {
    ""name"": ""list_live_inventory"",
    ""title"": ""List owned items and containers in the live game"",
    ""description"": ""List the items and containers the player owns in the loaded shop, including the faucet when a water tap is unlocked. Search by item name, identifier or container."",
    ""inputSchema"": {
      ""type"": ""object"",
      ""properties"": {
        ""query"": { ""type"": ""string"", ""minLength"": 1, ""maxLength"": 160 },
        ""limit"": { ""type"": ""integer"", ""minimum"": 1, ""maximum"": 100, ""default"": 35 },
        ""offset"": { ""type"": ""integer"", ""minimum"": 0, ""maximum"": 100000, ""default"": 0 }
      },
      ""additionalProperties"": false
    },
    ""annotations"": { ""readOnlyHint"": true, ""openWorldHint"": false }
  }
]";

        /// <summary>Checks the arguments. Returns what is wrong with them, or null.</summary>
        public static string Read(string tool, JObject arguments, out string command, out string query, out int limit, out int offset)
        {
            command = tool == "get_live_shop" ? "status" : "inventory";
            query = null;
            limit = 35;
            offset = 0;
            foreach (var argument in arguments)
            {
                if (tool == "list_live_inventory" && argument.Key == "query")
                {
                    query = argument.Value.Type == JTokenType.String ? ((string)argument.Value).Trim() : "";
                    if (query.Length < 1 || query.Length > 160) return "query must be 1 to 160 characters of text.";
                }
                else if (tool == "list_live_inventory" && argument.Key == "limit")
                {
                    if (!Whole(argument.Value, 1, 100, out limit)) return "limit must be a whole number from 1 to 100.";
                }
                else if (tool == "list_live_inventory" && argument.Key == "offset")
                {
                    if (!Whole(argument.Value, 0, 100000, out offset)) return "offset must be a whole number from 0 to 100000.";
                }
                else return "Unknown argument '" + argument.Key + "'.";
            }
            return null;
        }

        private static bool Whole(JToken value, int minimum, int maximum, out int number)
        {
            number = 0;
            // The text form avoids an overflow on numbers larger than a long.
            return value.Type == JTokenType.Integer && int.TryParse(value.ToString(), out number) && number >= minimum && number <= maximum;
        }
    }
}
