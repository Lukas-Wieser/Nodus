using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Nodus.FreeCAD
{
    /// <summary>Error reported by the bridge inside FreeCAD (bad profile, unknown object, ...).</summary>
    public sealed class FreeCadException : Exception
    {
        public FreeCadException(string message) : base(message) { }
    }

    /// <summary>
    /// Connection to the NodusBridge running inside FreeCAD: one JSON request per line over TCP (127.0.0.1).
    /// Thread safe; reconnects automatically after FreeCAD was restarted.
    /// </summary>
    public sealed class FreeCadClient : IDisposable
    {
        public const int DefaultPort = 47800;

        private readonly object _lock = new object();
        private TcpClient _tcp;
        private StreamReader _reader;
        private StreamWriter _writer;
        private int _nextId;

        public FreeCadClient(string host = "127.0.0.1", int port = DefaultPort)
        {
            HostName = host;
            Port = port;
        }

        public string HostName { get; }
        public int Port { get; }
        public int ConnectTimeoutMs { get; set; } = 1500;
        public int ReadTimeoutMs { get; set; } = 120000;
        public bool IsOpen { get { lock (_lock) return _tcp != null && _tcp.Connected; } }

        /// <summary>Port from env NODUS_FREECAD_PORT, otherwise <see cref="DefaultPort"/>.</summary>
        public static int PortFromEnvironment() =>
            int.TryParse(Environment.GetEnvironmentVariable("NODUS_FREECAD_PORT"), out var p) && p > 0 ? p : DefaultPort;

        private void Open()
        {
            Close();
            var tcp = new TcpClient { NoDelay = true };
            var ar = tcp.BeginConnect(HostName, Port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(ConnectTimeoutMs))
            {
                tcp.Close();
                throw new IOException($"FreeCAD bridge not reachable on {HostName}:{Port} (timeout). Start FreeCAD with the NodusBridge addon.");
            }
            try { tcp.EndConnect(ar); }
            catch (SocketException ex)
            {
                tcp.Close();
                throw new IOException($"FreeCAD bridge not reachable on {HostName}:{Port} ({ex.SocketErrorCode}). Start FreeCAD with the NodusBridge addon.", ex);
            }
            tcp.ReceiveTimeout = ReadTimeoutMs;
            var st = tcp.GetStream();
            _tcp = tcp;
            _reader = new StreamReader(st, new UTF8Encoding(false));
            _writer = new StreamWriter(st, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        }

        public void Close()
        {
            try { _tcp?.Close(); } catch { }
            _tcp = null; _reader = null; _writer = null;
        }

        public void Dispose() { lock (_lock) Close(); }

        /// <summary>Sends a command and returns its result. Throws <see cref="FreeCadException"/> for errors inside FreeCAD, IOException when not connected.</summary>
        public JsonNode Call(string cmd, JsonObject args = null)
        {
            lock (_lock)
            {
                for (int attempt = 0; ; attempt++)
                {
                    try
                    {
                        if (_tcp == null || !_tcp.Connected) Open();
                        var id = ++_nextId;
                        var req = new JsonObject { ["id"] = id, ["cmd"] = cmd, ["args"] = args ?? new JsonObject() };
                        _writer.WriteLine(req.ToJsonString());
                        var line = _reader.ReadLine();
                        if (line == null) throw new IOException("FreeCAD closed the connection.");
                        var resp = JsonNode.Parse(line) as JsonObject ?? throw new IOException("Invalid answer from FreeCAD.");
                        if (resp["ok"]?.GetValue<bool>() != true) throw new FreeCadException((string)resp["error"] ?? "FreeCAD error");
                        return resp["result"];
                    }
                    catch (IOException) when (attempt == 0) { Close(); }   // stale connection (FreeCAD restarted): retry once
                    catch (ObjectDisposedException) when (attempt == 0) { Close(); }
                    catch (IOException) { Close(); throw; }
                }
            }
        }

        /// <summary>Like <see cref="Call"/> but never throws for connection problems.</summary>
        public bool TryPing(out JsonNode info, out string error)
        {
            try { info = Call("ping"); error = null; return true; }
            catch (Exception ex) { info = null; error = ex.Message; return false; }
        }
    }
}
