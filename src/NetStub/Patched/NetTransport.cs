#region License
/* XbligPort networking for FNA.NetStub
 * A small reliable-UDP transport used to give XNA's NetworkSession real System Link / online play.
 * Released under the Microsoft Public License, like FNA.NetStub.
 */
#endregion

#region Using Statements
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
#endregion

namespace Microsoft.Xna.Framework.Net
{
	/// <summary>Settings from the [Network] section of xblig.ini next to the game.</summary>
	internal static class NetConfig
	{
		public const int ProtocolVersion = 1;

		private static Dictionary<string, string> values;

		private static void Load()
		{
			if (values != null) return;
			values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			try
			{
				string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "xblig.ini");
				if (!File.Exists(path)) return;
				bool inNet = false;
				foreach (string raw in File.ReadAllLines(path))
				{
					string line = raw.Trim();
					if (line.Length == 0 || line[0] == ';' || line[0] == '#') continue;
					if (line[0] == '[')
					{
						inNet = line.Equals("[Network]", StringComparison.OrdinalIgnoreCase);
						continue;
					}
					int eq = line.IndexOf('=');
					if (!inNet || eq <= 0) continue;
					values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
				}
			}
			catch
			{
			}
		}

		public static string Get(string key, string fallback)
		{
			Load();
			string env = Environment.GetEnvironmentVariable("XBLIG_" + key.ToUpperInvariant());
			if (!string.IsNullOrEmpty(env)) return env;
			string v;
			return values.TryGetValue(key, out v) && v.Length > 0 ? v : fallback;
		}

		public static int GetInt(string key, int fallback)
		{
			int v;
			return int.TryParse(Get(key, ""), out v) ? v : fallback;
		}

		public static string PlayerName
		{
			get
			{
				string name = Get("PlayerName", "");
				if (name.Length == 0)
				{
					try { name = Environment.UserName; } catch { }
				}
				if (string.IsNullOrEmpty(name)) name = "Player";
				return name.Length > 15 ? name.Substring(0, 15) : name;
			}
		}

		/// <summary>UDP port a hosted game listens on (and that LAN searches ask).</summary>
		public static int Port
		{
			get { return GetInt("Port", 31337); }
		}

		/// <summary>Extra addresses (comma separated, "host" or "host:port") asked directly when searching for games.</summary>
		public static string[] Hosts
		{
			get
			{
				return Get("JoinAddress", "").Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
			}
		}

		/// <summary>[Network] Mode=Steam: find, join and invite through Steam (lobbies + Steam's relay network).</summary>
		public static bool UseSteam
		{
			get { return Get("Mode", "").Equals("Steam", StringComparison.OrdinalIgnoreCase); }
		}

		/// <summary>Steam App ID used for Steam mode; 480 is Valve's shared test app ("Spacewar").</summary>
		public static uint SteamAppId
		{
			get { return (uint) Math.Max(1, GetInt("SteamAppId", 480)); }
		}

		/// <summary>Only games with the same key find each other.</summary>
		public static string GameKey
		{
			get
			{
				try
				{
					System.Reflection.Assembly a = System.Reflection.Assembly.GetEntryAssembly();
					if (a != null) return a.GetName().Name;
				}
				catch
				{
				}
				return "xblig";
			}
		}

		public static void Log(string line)
		{
			try
			{
				File.AppendAllText(
					Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "network.log"),
					DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\r\n"
				);
			}
			catch
			{
			}
		}
	}

	internal sealed class NetPeer
	{
		internal sealed class Frame
		{
			public uint Seq;
			public byte Flags;
			public byte[] Data;
			public long SentAt;
			public int Tries;
		}

		public IPEndPoint EndPoint;      // UDP peers
		public ulong SteamId;            // Steam peers
		public uint ConnId;
		public long LastSend;
		public object Tag;
		public volatile bool Dead;
		public NetworkSessionEndReason DeadReason = NetworkSessionEndReason.Disconnected;

		// reliable, in-order stream
		public uint NextSendSeq;
		public readonly Queue<Frame> Pending = new Queue<Frame>();
		public readonly Dictionary<uint, Frame> InFlight = new Dictionary<uint, Frame>();
		public uint NextRecvSeq;
		public readonly Dictionary<uint, Frame> RecvBuffer = new Dictionary<uint, Frame>();
		public readonly MemoryStream Assembling = new MemoryStream();

		// unreliable
		public uint NextUnreliableSeq = 1;
		public uint LastUnreliableSeq;

		public long LastHeard;
		public long LastPing;
		public double RttMs = 50;

		public long BytesSent;
		public long BytesReceived;
	}

	internal struct NetIncoming
	{
		public NetPeer Peer;
		public byte[] Data;
	}

	/// <summary>The connection layer NetworkSession talks to: plain UDP (NetTransport) or Steam (SteamLink).</summary>
	internal abstract class NetLink : IDisposable
	{
		public readonly ConcurrentQueue<NetIncoming> Inbox = new ConcurrentQueue<NetIncoming>();
		public readonly ConcurrentQueue<NetPeer> DeadPeers = new ConcurrentQueue<NetPeer>();

		/// <summary>Hosts accept new peers that start talking to them.</summary>
		public volatile bool AcceptNewPeers;

		public abstract long Now { get; }
		public abstract List<NetPeer> Peers { get; }
		public abstract void SendReliable(NetPeer p, byte[] msg);
		public abstract void SendUnreliable(NetPeer p, byte[] msg, bool inOrder);
		public abstract void Disconnect(NetPeer p, bool notify);
		public abstract bool IsFlushed(NetPeer p);
		public abstract string Describe(NetPeer p);

		/// <summary>Hosts: what searches should see (null = not joinable right now).</summary>
		public virtual void Publish(byte[] sessionInfo)
		{
		}

		public abstract void Dispose();
	}

	/// <summary>
	/// One UDP socket: connectionless discovery queries, plus a reliable in-order stream and an unreliable
	/// channel to each connected peer. A background thread receives, acknowledges, resends and pings; complete
	/// messages are handed over through <see cref="Inbox"/> and handled by NetworkSession.Update on the game thread.
	/// </summary>
	internal sealed class NetTransport : NetLink
	{
		private const byte Magic0 = (byte) 'X', Magic1 = (byte) 'B', Version = 1;
		private const int HeaderSize = 8;
		private const int MaxFragment = 1100;
		private const int Window = 256;

		internal const byte TQuery = 0x10, TQueryReply = 0x11, TReliable = 0x20, TAck = 0x21,
			TUnreliable = 0x22, TPing = 0x23, TPong = 0x24, TDisconnect = 0x25;

		private readonly Socket socket;
		private readonly Thread thread;
		private volatile bool running = true;
		private readonly object gate = new object();
		private readonly Dictionary<string, NetPeer> peers = new Dictionary<string, NetPeer>();
		private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		private static readonly Random random = new Random();

		public readonly ConcurrentQueue<KeyValuePair<IPEndPoint, byte[]>> QueryReplies = new ConcurrentQueue<KeyValuePair<IPEndPoint, byte[]>>();

		/// <summary>Answers a discovery query (runs on the network thread); return null to stay silent.</summary>
		public volatile Func<byte[], byte[]> QueryHandler;

		public int Port { get; private set; }

		public override long Now
		{
			get { return clock.ElapsedMilliseconds; }
		}

		public NetTransport(int port)
		{
			socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
			socket.EnableBroadcast = true;
			try
			{
				// Windows: don't fail receives because an earlier datagram hit a closed port
				const int SIO_UDP_CONNRESET = -1744830452;
				socket.IOControl(SIO_UDP_CONNRESET, new byte[] { 0, 0, 0, 0 }, null);
			}
			catch
			{
			}
			try
			{
				socket.Bind(new IPEndPoint(IPAddress.Any, port));
			}
			catch (SocketException)
			{
				if (port == 0) throw;
				NetConfig.Log("Port " + port + " is in use; using a random port (other PCs will not find this game by searching).");
				socket.Bind(new IPEndPoint(IPAddress.Any, 0));
			}
			Port = ((IPEndPoint) socket.LocalEndPoint).Port;
			socket.ReceiveBufferSize = 1 << 20;
			socket.SendBufferSize = 1 << 20;

			thread = new Thread(Run);
			thread.IsBackground = true;
			thread.Name = "XbligPort network";
			thread.Start();
		}

		#region Peers

		private static string Key(IPEndPoint ep)
		{
			return ep.ToString();
		}

		public NetPeer Connect(IPEndPoint endPoint)
		{
			NetPeer p = new NetPeer();
			p.EndPoint = endPoint;
			lock (random) p.ConnId = (uint) random.Next(1, int.MaxValue);
			p.LastHeard = Now;
			lock (gate) peers[Key(endPoint)] = p;
			return p;
		}

		public override List<NetPeer> Peers
		{
			get
			{
				lock (gate) return new List<NetPeer>(peers.Values);
			}
		}

		public override string Describe(NetPeer p)
		{
			return p.EndPoint == null ? "?" : p.EndPoint.ToString();
		}

		public override void Disconnect(NetPeer p, bool notify)
		{
			if (notify) SendRaw(p.EndPoint, TDisconnect, p.ConnId, null, 0, 0);
			lock (gate)
			{
				NetPeer cur;
				if (peers.TryGetValue(Key(p.EndPoint), out cur) && cur == p) peers.Remove(Key(p.EndPoint));
			}
			p.Dead = true;
		}

		private void Kill(NetPeer p, NetworkSessionEndReason reason)
		{
			if (p.Dead) return;
			p.DeadReason = reason;
			p.Dead = true;
			lock (gate)
			{
				NetPeer cur;
				if (peers.TryGetValue(Key(p.EndPoint), out cur) && cur == p) peers.Remove(Key(p.EndPoint));
			}
			DeadPeers.Enqueue(p);
		}

		#endregion

		#region Sending

		public override void SendReliable(NetPeer p, byte[] msg)
		{
			if (p.Dead) return;
			lock (gate)
			{
				int off = 0;
				do
				{
					int n = Math.Min(MaxFragment, msg.Length - off);
					NetPeer.Frame f = new NetPeer.Frame();
					f.Seq = p.NextSendSeq++;
					f.Data = new byte[n];
					Buffer.BlockCopy(msg, off, f.Data, 0, n);
					off += n;
					f.Flags = (byte) (off >= msg.Length ? 1 : 0);
					p.Pending.Enqueue(f);
				} while (off < msg.Length);
				Pump(p);
			}
		}

		public override void SendUnreliable(NetPeer p, byte[] msg, bool inOrder)
		{
			if (p.Dead) return;
			if (msg.Length > MaxFragment)
			{
				// too big for one datagram: deliver it whole instead
				SendReliable(p, msg);
				return;
			}
			uint seq;
			lock (gate) seq = p.NextUnreliableSeq++;
			byte[] body = new byte[5 + msg.Length];
			WriteUInt(body, 0, seq);
			body[4] = (byte) (inOrder ? 1 : 0);
			Buffer.BlockCopy(msg, 0, body, 5, msg.Length);
			SendRaw(p.EndPoint, TUnreliable, p.ConnId, body, 0, body.Length);
			p.BytesSent += body.Length + HeaderSize;
		}

		public void SendQuery(IPEndPoint ep, byte[] payload)
		{
			SendRaw(ep, TQuery, 0, payload, 0, payload.Length);
		}

		// call with gate held
		private void Pump(NetPeer p)
		{
			long now = Now;
			while (p.InFlight.Count < Window && p.Pending.Count > 0)
			{
				NetPeer.Frame f = p.Pending.Dequeue();
				p.InFlight[f.Seq] = f;
				SendFrame(p, f, now);
			}
		}

		private void SendFrame(NetPeer p, NetPeer.Frame f, long now)
		{
			byte[] body = new byte[5 + f.Data.Length];
			WriteUInt(body, 0, f.Seq);
			body[4] = f.Flags;
			Buffer.BlockCopy(f.Data, 0, body, 5, f.Data.Length);
			f.SentAt = now;
			f.Tries += 1;
			SendRaw(p.EndPoint, TReliable, p.ConnId, body, 0, body.Length);
			p.BytesSent += body.Length + HeaderSize;
		}

		private void SendRaw(IPEndPoint ep, byte type, uint connId, byte[] payload, int offset, int count)
		{
			byte[] dgram = new byte[HeaderSize + count];
			dgram[0] = Magic0;
			dgram[1] = Magic1;
			dgram[2] = Version;
			dgram[3] = type;
			WriteUInt(dgram, 4, connId);
			if (count > 0) Buffer.BlockCopy(payload, offset, dgram, HeaderSize, count);
			try
			{
				socket.SendTo(dgram, ep);
			}
			catch (Exception)
			{
				// unreachable broadcast address etc.; reliability will retry real traffic
			}
		}

		#endregion

		#region Network thread

		private void Run()
		{
			byte[] buf = new byte[65536];
			long lastTick = 0;
			while (running)
			{
				try
				{
					if (socket.Poll(5000, SelectMode.SelectRead))
					{
						EndPoint from = new IPEndPoint(IPAddress.Any, 0);
						int n = socket.ReceiveFrom(buf, ref from);
						Handle((IPEndPoint) from, buf, n);
					}
				}
				catch (ObjectDisposedException)
				{
					break;
				}
				catch (SocketException)
				{
				}
				catch (Exception e)
				{
					NetConfig.Log("network thread: " + e);
				}

				long now = Now;
				if (now - lastTick >= 10)
				{
					lastTick = now;
					try
					{
						Tick(now);
					}
					catch (Exception e)
					{
						NetConfig.Log("network tick: " + e);
					}
				}
			}
		}

		private void Handle(IPEndPoint from, byte[] buf, int n)
		{
			if (n < HeaderSize || buf[0] != Magic0 || buf[1] != Magic1 || buf[2] != Version) return;
			byte type = buf[3];
			uint connId = ReadUInt(buf, 4);
			int bodyLen = n - HeaderSize;

			if (type == TQuery)
			{
				Func<byte[], byte[]> handler = QueryHandler;
				if (handler == null) return;
				byte[] q = new byte[bodyLen];
				Buffer.BlockCopy(buf, HeaderSize, q, 0, bodyLen);
				byte[] reply = handler(q);
				if (reply != null) SendRaw(from, TQueryReply, connId, reply, 0, reply.Length);
				return;
			}
			if (type == TQueryReply)
			{
				byte[] r = new byte[bodyLen];
				Buffer.BlockCopy(buf, HeaderSize, r, 0, bodyLen);
				QueryReplies.Enqueue(new KeyValuePair<IPEndPoint, byte[]>(from, r));
				return;
			}

			lock (gate)
			{
				NetPeer p;
				peers.TryGetValue(Key(from), out p);
				if (p != null && p.ConnId != connId)
				{
					if (!AcceptNewPeers) return;   // stale datagram from an older connection
					// the same address came back with a new connection: the old one is gone
					Kill(p, NetworkSessionEndReason.Disconnected);
					p = null;
				}
				if (p == null)
				{
					if (!AcceptNewPeers || type != TReliable) return;
					p = new NetPeer();
					p.EndPoint = from;
					p.ConnId = connId;
					peers[Key(from)] = p;
				}
				p.LastHeard = Now;
				p.BytesReceived += n;

				switch (type)
				{
					case TReliable:
					{
						if (bodyLen < 5) return;
						uint seq = ReadUInt(buf, HeaderSize);
						byte flags = buf[HeaderSize + 4];
						if (seq >= p.NextRecvSeq && seq - p.NextRecvSeq < 65536 && !p.RecvBuffer.ContainsKey(seq))
						{
							NetPeer.Frame f = new NetPeer.Frame();
							f.Seq = seq;
							f.Flags = flags;
							f.Data = new byte[bodyLen - 5];
							Buffer.BlockCopy(buf, HeaderSize + 5, f.Data, 0, f.Data.Length);
							p.RecvBuffer[seq] = f;
							NetPeer.Frame next;
							while (p.RecvBuffer.TryGetValue(p.NextRecvSeq, out next))
							{
								p.RecvBuffer.Remove(p.NextRecvSeq);
								p.NextRecvSeq += 1;
								p.Assembling.Write(next.Data, 0, next.Data.Length);
								if ((next.Flags & 1) != 0)
								{
									NetIncoming inc = new NetIncoming();
									inc.Peer = p;
									inc.Data = p.Assembling.ToArray();
									p.Assembling.SetLength(0);
									Inbox.Enqueue(inc);
								}
							}
						}
						byte[] ack = new byte[8];
						WriteUInt(ack, 0, p.NextRecvSeq);
						WriteUInt(ack, 4, seq);
						SendRaw(from, TAck, p.ConnId, ack, 0, 8);
						break;
					}
					case TAck:
					{
						if (bodyLen < 8) return;
						uint cumulative = ReadUInt(buf, HeaderSize);
						uint seq = ReadUInt(buf, HeaderSize + 4);
						NetPeer.Frame f;
						if (p.InFlight.TryGetValue(seq, out f))
						{
							if (f.Tries == 1)
							{
								double sample = Now - f.SentAt;
								p.RttMs = p.RttMs * 0.875 + sample * 0.125;
							}
							p.InFlight.Remove(seq);
						}
						if (p.InFlight.Count > 0)
						{
							List<uint> done = null;
							foreach (uint s in p.InFlight.Keys)
							{
								if (s < cumulative)
								{
									if (done == null) done = new List<uint>();
									done.Add(s);
								}
							}
							if (done != null) foreach (uint s in done) p.InFlight.Remove(s);
						}
						Pump(p);
						break;
					}
					case TUnreliable:
					{
						if (bodyLen < 5) return;
						uint seq = ReadUInt(buf, HeaderSize);
						bool inOrder = (buf[HeaderSize + 4] & 1) != 0;
						if (inOrder && seq <= p.LastUnreliableSeq) return;
						if (seq > p.LastUnreliableSeq) p.LastUnreliableSeq = seq;
						NetIncoming inc = new NetIncoming();
						inc.Peer = p;
						inc.Data = new byte[bodyLen - 5];
						Buffer.BlockCopy(buf, HeaderSize + 5, inc.Data, 0, inc.Data.Length);
						Inbox.Enqueue(inc);
						break;
					}
					case TPing:
						SendRaw(from, TPong, p.ConnId, buf, HeaderSize, bodyLen);
						break;
					case TPong:
						if (bodyLen >= 4)
						{
							double sample = Now - ReadUInt(buf, HeaderSize);
							if (sample >= 0 && sample < 10000) p.RttMs = p.RttMs * 0.875 + sample * 0.125;
						}
						break;
					case TDisconnect:
						Kill(p, NetworkSessionEndReason.Disconnected);
						break;
				}
			}
		}

		private void Tick(long now)
		{
			lock (gate)
			{
				foreach (NetPeer p in new List<NetPeer>(peers.Values))
				{
					if (now - p.LastHeard > 15000)
					{
						NetConfig.Log("connection to " + p.EndPoint + " timed out");
						Kill(p, NetworkSessionEndReason.Disconnected);
						continue;
					}
					long rto = (long) Math.Min(1000, Math.Max(120, p.RttMs * 2 + 30));
					bool dead = false;
					foreach (NetPeer.Frame f in p.InFlight.Values)
					{
						if (now - f.SentAt >= rto * Math.Min(f.Tries, 4))
						{
							if (f.Tries > 60)
							{
								dead = true;
								break;
							}
							SendFrame(p, f, now);
						}
					}
					if (dead)
					{
						NetConfig.Log("connection to " + p.EndPoint + " lost (no acknowledgements)");
						Kill(p, NetworkSessionEndReason.Disconnected);
						continue;
					}
					Pump(p);
					if (now - p.LastPing >= 1000)
					{
						p.LastPing = now;
						byte[] t = new byte[4];
						WriteUInt(t, 0, (uint) now);
						SendRaw(p.EndPoint, TPing, p.ConnId, t, 0, 4);
					}
				}
			}
		}

		/// <summary>True when everything queued for this peer has been acknowledged.</summary>
		public override bool IsFlushed(NetPeer p)
		{
			lock (gate) return p.InFlight.Count == 0 && p.Pending.Count == 0;
		}

		#endregion

		public override void Dispose()
		{
			running = false;
			try
			{
				socket.Close();
			}
			catch
			{
			}
			try
			{
				if (Thread.CurrentThread != thread) thread.Join(500);
			}
			catch
			{
			}
		}

		#region Helpers

		internal static void WriteUInt(byte[] b, int o, uint v)
		{
			b[o] = (byte) v;
			b[o + 1] = (byte) (v >> 8);
			b[o + 2] = (byte) (v >> 16);
			b[o + 3] = (byte) (v >> 24);
		}

		internal static uint ReadUInt(byte[] b, int o)
		{
			return (uint) (b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
		}

		/// <summary>Where to send a LAN search: every interface's broadcast address, plus this PC.</summary>
		internal static List<IPEndPoint> SearchTargets(int port)
		{
			List<IPEndPoint> list = new List<IPEndPoint>();
			list.Add(new IPEndPoint(IPAddress.Broadcast, port));
			list.Add(new IPEndPoint(IPAddress.Loopback, port));
			try
			{
				foreach (System.Net.NetworkInformation.NetworkInterface ni in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
				{
					if (ni.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
					foreach (System.Net.NetworkInformation.UnicastIPAddressInformation ua in ni.GetIPProperties().UnicastAddresses)
					{
						if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
						byte[] a = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
						byte[] b = new byte[4];
						for (int i = 0; i < 4; i += 1) b[i] = (byte) (a[i] | ~m[i]);
						IPEndPoint ep = new IPEndPoint(new IPAddress(b), port);
						if (!list.Exists(x => x.Equals(ep))) list.Add(ep);
					}
				}
			}
			catch
			{
			}
			foreach (string h in NetConfig.Hosts)
			{
				IPEndPoint ep = ParseHost(h, port);
				if (ep != null && !list.Exists(x => x.Equals(ep))) list.Add(ep);
			}
			return list;
		}

		internal static IPEndPoint ParseHost(string text, int defaultPort)
		{
			try
			{
				string host = text.Trim();
				int port = defaultPort;
				int colon = host.LastIndexOf(':');
				if (colon > 0 && host.IndexOf(':') == colon)
				{
					port = int.Parse(host.Substring(colon + 1));
					host = host.Substring(0, colon);
				}
				IPAddress ip;
				if (!IPAddress.TryParse(host, out ip))
				{
					foreach (IPAddress a in Dns.GetHostAddresses(host))
					{
						if (a.AddressFamily == AddressFamily.InterNetwork)
						{
							ip = a;
							break;
						}
					}
				}
				return ip == null ? null : new IPEndPoint(ip, port);
			}
			catch
			{
				return null;
			}
		}

		#endregion
	}
}
