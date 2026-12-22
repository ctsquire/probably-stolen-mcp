using System;
using System.Threading;
using Newtonsoft.Json.Linq;

namespace ProbablyStolenMcpBridge
{
    /// <summary>
    /// Runs the in-mod server outside the game, ticking it about 60 times a second as the game would, with
    /// made-up tool replies. Used by test/in-mod-server.ts. build.ps1 does not compile this folder into the mod.
    /// </summary>
    internal static class Host
    {
        private static int Main(string[] args)
        {
            var server = new McpServer(int.Parse(args[0]), "test", McpTools.Definitions, Call, error => Console.Error.WriteLine(error));
            server.Start();
            Console.WriteLine("listening");
            while (true) { server.Tick(); Thread.Sleep(16); }
        }

        private static McpToolReply Call(string tool, JObject arguments)
        {
            string command, query;
            int limit, offset;
            string problem = McpTools.Read(tool, arguments, out command, out query, out limit, out offset);
            if (problem != null) return new McpToolReply { Text = problem, IsError = true };
            if (query == "throw") throw new InvalidOperationException("made-up failure");
            // Larger than a socket buffer, so the reply has to be sent over several frames.
            string padding = query == "large" ? new string('\u00e9', 3000000) : "";
            return new McpToolReply { Text = new JObject { { "ok", true }, { "atMainMenu", true }, { "command", command }, { "query", query }, { "limit", limit }, { "offset", offset }, { "padding", padding } }.ToString() };
        }
    }
}
