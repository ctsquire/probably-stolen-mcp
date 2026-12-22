using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ProbablyStolenMcpBridge
{
    /// <summary>What a tool call returns to the AI app.</summary>
    internal struct McpToolReply
    {
        public string Text;
        public bool IsError;
    }

    /// <summary>
    /// Prototype: an MCP server (Streamable HTTP, stateless, JSON replies only) inside the mod, so an AI app
    /// can connect without a separate helper. It has no Unity or game references, so it can also be built and
    /// tested outside the game.
    ///
    /// The game refuses mods that start threads, so every socket is non-blocking and Tick() moves them along
    /// once a frame. That also means tool calls already run on Unity's main thread.
    ///
    /// Only this computer can reach it (loopback). Web pages in the player's browser are kept out by refusing
    /// any Origin header, any Host other than the loopback address (DNS rebinding), and any body that is not
    /// declared as JSON (which a page cannot send across origins without a preflight).
    ///
    /// Connections stay open so that the caller closes them. When the server closed first, tests on a PC
    /// with AdGuard, which intercepts local connections, lost about 1 in 100 single replies and up to half of a burst.
    /// </summary>
    internal sealed class McpServer
    {
        public const int DefaultPort = 43489;
        private const string LatestProtocol = "2025-11-25";
        private static readonly string[] Protocols = { LatestProtocol, "2025-06-18", "2025-03-26" };
        private const int MaxConnections = 64;
        /// <summary>Windows refuses callers beyond this; they also queue here while a loading screen holds up frames.</summary>
        private const int ListenBacklog = 200;
        private const int MaxHeaderBytes = 16 * 1024;
        private const int MaxBodyBytes = 64 * 1024;
        /// <summary>How long one request may take to arrive, and one reply to be collected.</summary>
        private static readonly TimeSpan TransferTime = TimeSpan.FromSeconds(15);
        /// <summary>How long a connection may wait for its next request. Told to callers, so they stop reusing it in time.</summary>
        private const int IdleSeconds = 60;
        /// <summary>How long a caller gets to close a finished connection before the server does.</summary>
        private static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(1);

        private readonly int port;
        private readonly string version;
        private readonly JArray tools;
        private readonly Func<string, JObject, McpToolReply> callTool;
        private readonly Action<Exception> logError;
        private readonly List<Connection> connections = new List<Connection>();
        private readonly byte[] readBuffer = new byte[16 * 1024];
        private TcpListener listener;

        public McpServer(int port, string version, string toolsJson, Func<string, JObject, McpToolReply> callTool, Action<Exception> logError)
        {
            this.port = port;
            this.version = version;
            tools = JArray.Parse(toolsJson);
            this.callTool = callTool;
            this.logError = logError;
        }

        /// <summary>Starts listening. Throws SocketException when another program holds the port.</summary>
        public void Start()
        {
            var starting = new TcpListener(IPAddress.Loopback, port);
            starting.ExclusiveAddressUse = true;
            starting.Start(ListenBacklog);
            listener = starting;
        }

        public void Stop()
        {
            if (listener != null) listener.Stop();
            listener = null;
            foreach (var connection in connections) connection.Socket.Close();
            connections.Clear();
        }

        /// <summary>Accepts, reads, answers and closes without ever waiting. Call once a frame.</summary>
        public void Tick()
        {
            if (listener == null) return;
            try
            {
                while (listener.Pending() && (connections.Count < MaxConnections || DropLongestIdle()))
                {
                    var socket = listener.AcceptSocket();
                    socket.Blocking = false;
                    socket.NoDelay = true;
                    connections.Add(new Connection { Socket = socket, Deadline = DateTime.UtcNow + TransferTime });
                }
            }
            catch (SocketException error) { logError(error); }

            for (int i = connections.Count - 1; i >= 0; i--)
            {
                var connection = connections[i];
                bool keep;
                try { keep = Advance(connection); }
                catch (SocketException) { keep = false; } // the caller went away
                catch (Exception error) { logError(error); keep = false; }
                if (keep && DateTime.UtcNow < connection.Deadline) continue;
                connection.Socket.Close();
                connections.RemoveAt(i);
            }
        }

        private sealed class Connection
        {
            public Socket Socket;
            public DateTime Deadline;
            public readonly MemoryStream Received = new MemoryStream();
            public int HeaderEnd = -1;
            public int BodyLength;
            public byte[] Reply;
            public int Sent;
            /// <summary>Waiting for the next request on a connection that has already been answered.</summary>
            public bool Idle;
            /// <summary>No further request is read after this reply.</summary>
            public bool Last;
            /// <summary>The last reply is sent; the rest is discarded until the caller closes.</summary>
            public bool Finished;
        }

        private bool DropLongestIdle()
        {
            Connection longest = null;
            foreach (var connection in connections)
                if (connection.Idle && (longest == null || connection.Deadline < longest.Deadline)) longest = connection;
            if (longest == null) return false;
            longest.Socket.Close();
            connections.Remove(longest);
            return true;
        }

        /// <summary>Moves one connection along, answering at most one request. Returns false when it is over.</summary>
        private bool Advance(Connection connection)
        {
            while (true)
            {
                if (connection.Reply == null && connection.Received.Length > 0)
                {
                    var answer = TryAnswer(connection);
                    if (answer != null)
                    {
                        connection.Reply = Bytes(answer, connection.Last);
                        connection.Deadline = DateTime.UtcNow + TransferTime;
                    }
                }
                if (connection.Reply != null && !connection.Finished)
                {
                    while (connection.Sent < connection.Reply.Length)
                    {
                        SocketError sending;
                        int sent = connection.Socket.Send(connection.Reply, connection.Sent, connection.Reply.Length - connection.Sent, SocketFlags.None, out sending);
                        if (sending == SocketError.WouldBlock) return true;
                        if (sending != SocketError.Success) return false;
                        connection.Sent += sent;
                    }
                    FinishReply(connection);
                    return true;
                }

                SocketError receiving;
                int count = connection.Socket.Receive(readBuffer, 0, readBuffer.Length, SocketFlags.None, out receiving);
                if (receiving == SocketError.WouldBlock) return true;
                if (receiving != SocketError.Success || count == 0) return false;
                if (connection.Finished) continue;
                if (connection.Idle)
                {
                    connection.Idle = false;
                    connection.Deadline = DateTime.UtcNow + TransferTime;
                }
                connection.Received.Write(readBuffer, 0, count);
            }
        }

        private static void FinishReply(Connection connection)
        {
            if (connection.Last)
            {
                connection.Finished = true;
                connection.Deadline = DateTime.UtcNow + CloseGrace;
                return;
            }
            // Keep whatever already arrived of the next request.
            int used = connection.HeaderEnd + connection.BodyLength;
            byte[] rest = connection.Received.ToArray();
            connection.Received.SetLength(0);
            connection.Received.Write(rest, used, rest.Length - used);
            connection.HeaderEnd = -1;
            connection.BodyLength = 0;
            connection.Reply = null;
            connection.Sent = 0;
            connection.Idle = connection.Received.Length == 0;
            connection.Deadline = DateTime.UtcNow + (connection.Idle ? TimeSpan.FromSeconds(IdleSeconds) : TransferTime);
        }

        /// <summary>Returns the reply once the whole request has arrived, or null.</summary>
        private HttpReply TryAnswer(Connection connection)
        {
            byte[] data = connection.Received.GetBuffer();
            int length = (int)connection.Received.Length;
            if (connection.HeaderEnd < 0)
            {
                int end = FindHeaderEnd(data, length);
                HttpReply refusal;
                if (end > MaxHeaderBytes || (end < 0 && length > MaxHeaderBytes)) refusal = Http(431, "The request headers are too large.");
                else if (end < 0) return null;
                else refusal = CheckHeaders(Encoding.ASCII.GetString(data, 0, end), connection);
                if (refusal != null)
                {
                    // Its body was not read, so nothing after it can be trusted to be a new request.
                    connection.Last = true;
                    return refusal;
                }
                connection.HeaderEnd = end + 4;
            }
            if (length - connection.HeaderEnd < connection.BodyLength) return null;
            return AnswerMessage(Encoding.UTF8.GetString(data, connection.HeaderEnd, connection.BodyLength));
        }

        private static int FindHeaderEnd(byte[] data, int length)
        {
            for (int i = 0; i + 3 < length; i++)
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            return -1;
        }

        /// <summary>Returns a refusal, or null when the body may be read.</summary>
        private HttpReply CheckHeaders(string head, Connection connection)
        {
            string[] lines = head.Split(new[] { "\r\n" }, StringSplitOptions.None);
            string[] first = lines[0].Split(' ');
            if (first.Length != 3 || !first[2].StartsWith("HTTP/1.", StringComparison.Ordinal)) return Http(400, "This is not an HTTP/1.1 request.");
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon <= 0) return Http(400, "A request header is malformed.");
                string name = lines[i].Substring(0, colon);
                if (headers.ContainsKey(name) && (Same(name, "Host") || Same(name, "Content-Length"))) return Http(400, "A request header is repeated.");
                headers[name] = lines[i].Substring(colon + 1).Trim();
            }

            string host;
            headers.TryGetValue("Host", out host);
            if (!Same(host, "127.0.0.1:" + port) && !Same(host, "localhost:" + port)) return Http(403, "Connect to 127.0.0.1 directly.");
            if (headers.ContainsKey("Origin")) return Http(403, "Web pages may not use this server.");
            if (first[1] != "/mcp") return Http(404, "The MCP server is at /mcp.");
            if (first[0] != "POST") return Http(405, "Send MCP messages with POST.", "Allow: POST\r\n");

            string contentType;
            headers.TryGetValue("Content-Type", out contentType);
            if (!Same((contentType ?? "").Split(';')[0].Trim(), "application/json")) return Http(415, "Send application/json.");
            string protocol;
            if (headers.TryGetValue("MCP-Protocol-Version", out protocol) && Array.IndexOf(Protocols, protocol) < 0)
                return Http(400, "This MCP protocol version is not supported.");

            string size;
            int bodyLength;
            if (headers.ContainsKey("Transfer-Encoding") || !headers.TryGetValue("Content-Length", out size)) return Http(411, "Send a Content-Length.");
            if (!int.TryParse(size, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out bodyLength))
                return Http(400, "The Content-Length is not a number.");
            if (bodyLength > MaxBodyBytes) return Http(413, "The request is too large.");
            connection.BodyLength = bodyLength;
            string wish;
            headers.TryGetValue("Connection", out wish);
            connection.Last = first[2] == "HTTP/1.0" || (wish ?? "").IndexOf("close", StringComparison.OrdinalIgnoreCase) >= 0;
            return null;
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private HttpReply AnswerMessage(string body)
        {
            JObject message;
            try
            {
                using (var reader = new JsonTextReader(new StringReader(body)) { DateParseHandling = DateParseHandling.None, MaxDepth = 32 })
                    message = JToken.ReadFrom(reader) as JObject;
            }
            catch (JsonException) { return RpcError(400, null, -32700, "The message is not valid JSON."); }
            if (message == null) return RpcError(400, null, -32600, "Send one JSON-RPC message at a time.");

            JToken id = message["id"];
            string method = Text(message["method"]);
            if (Text(message["jsonrpc"]) != "2.0") return RpcError(400, null, -32600, "This is not a JSON-RPC 2.0 message.");
            // Notifications, and replies to requests this server never sends, need no answer.
            if (id == null) return Http(202, null);
            if (id.Type != JTokenType.String && id.Type != JTokenType.Integer) return RpcError(400, null, -32600, "The id must be a string or a whole number.");
            if (method == null) return Http(202, null);

            var parameters = message["params"] as JObject ?? new JObject();
            switch (method)
            {
                case "initialize":
                    string wanted = Text(parameters["protocolVersion"]);
                    return RpcResult(id, new JObject
                    {
                        { "protocolVersion", Array.IndexOf(Protocols, wanted) >= 0 ? wanted : LatestProtocol },
                        { "capabilities", new JObject { { "tools", new JObject() } } },
                        { "serverInfo", new JObject { { "name", "probably-stolen" }, { "version", version } } },
                    });
                case "ping":
                    return RpcResult(id, new JObject());
                case "tools/list":
                    return RpcResult(id, new JObject { { "tools", tools.DeepClone() } });
                case "tools/call":
                    return CallTool(id, parameters);
                default:
                    return RpcError(200, id, -32601, "Unknown method.");
            }
        }

        private HttpReply CallTool(JToken id, JObject parameters)
        {
            string name = Text(parameters["name"]);
            bool known = false;
            foreach (JToken tool in tools) known |= name != null && Text(tool["name"]) == name;
            if (!known) return RpcError(200, id, -32602, "Unknown tool.");
            JToken given = parameters["arguments"];
            if (given != null && given.Type != JTokenType.Object && given.Type != JTokenType.Null)
                return RpcError(200, id, -32602, "The tool arguments must be an object.");

            McpToolReply reply;
            try { reply = callTool(name, given as JObject ?? new JObject()); }
            catch (Exception error)
            {
                logError(error);
                reply = new McpToolReply { Text = "The game hit an error (" + error.GetType().Name + ": " + error.Message + ").", IsError = true };
            }
            return RpcResult(id, new JObject
            {
                { "content", new JArray(new JObject { { "type", "text" }, { "text", reply.Text } }) },
                { "isError", reply.IsError },
            });
        }

        private static string Text(JToken token)
        {
            return token != null && token.Type == JTokenType.String ? (string)token : null;
        }

        private static HttpReply RpcResult(JToken id, JObject result)
        {
            return Json(200, new JObject { { "jsonrpc", "2.0" }, { "id", id.DeepClone() }, { "result", result } });
        }

        private static HttpReply RpcError(int status, JToken id, int code, string message)
        {
            return Json(status, new JObject
            {
                { "jsonrpc", "2.0" }, { "id", id == null ? JValue.CreateNull() : id.DeepClone() },
                { "error", new JObject { { "code", code }, { "message", message } } },
            });
        }

        private sealed class HttpReply
        {
            public int Status;
            public string ContentType;
            public string Text;
            public string ExtraHeaders;
        }

        private static HttpReply Json(int status, JObject body)
        {
            return new HttpReply { Status = status, ContentType = "application/json", Text = body.ToString(Formatting.None), ExtraHeaders = "" };
        }

        private static HttpReply Http(int status, string text, string extraHeaders = "")
        {
            return new HttpReply { Status = status, ContentType = "text/plain; charset=utf-8", Text = text ?? "", ExtraHeaders = extraHeaders };
        }

        /// <summary>A caller must hear that the connection ends here, or it sends its next request into a closed one.</summary>
        private static byte[] Bytes(HttpReply reply, bool last)
        {
            byte[] body = Encoding.UTF8.GetBytes(reply.Text);
            byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 " + reply.Status + " " + (reply.Status < 300 ? "OK" : "Refused") +
                "\r\nContent-Type: " + reply.ContentType + "\r\nContent-Length: " + body.Length + "\r\nCache-Control: no-store\r\n" +
                (last ? "Connection: close\r\n" : "Keep-Alive: timeout=" + IdleSeconds + "\r\n") + reply.ExtraHeaders + "\r\n");
            var all = new byte[head.Length + body.Length];
            Buffer.BlockCopy(head, 0, all, 0, head.Length);
            Buffer.BlockCopy(body, 0, all, head.Length, body.Length);
            return all;
        }
    }
}
