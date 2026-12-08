#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 *
 * XbligPort: real System Link / online play over UDP (see NetTransport.cs).
 * The host PC is the hub: every other PC connects to it, and it relays data between them.
 */
#endregion

#region Using Statements
using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Collections.Generic;

using Microsoft.Xna.Framework.GamerServices;
#endregion

namespace Microsoft.Xna.Framework.Net
{
	public sealed class NetworkSession : IDisposable
	{
		#region Public Constants

		public const int MaxSupportedGamers = 31;
		public const int MaxPreviousGamers = 10;

		#endregion

		#region Network Event Structure

		internal enum NetworkEventType
		{
			PacketSend,
			GamerJoin,
			GamerLeave,
			HostChange,
			StateChange
		}

		internal struct NetworkEvent
		{
			public NetworkEventType Type;

			public NetworkGamer Gamer;
			public byte[] Packet;
			public SendDataOptions Reliable;
			public NetworkSessionState State;
			public NetworkSessionEndReason Reason;
			public NetworkGamer Sender;
		}

		#endregion

		#region Wire Message Kinds

		private const byte MJoinRequest = 1, MJoinAccept = 2, MJoinDeny = 3, MGamerJoined = 4, MGamerLeft = 5,
			MState = 6, MReady = 7, MProperties = 8, MData = 9, MEnd = 10, MResetReady = 11, MBye = 12;

		private const byte AllGamersId = 255;

		#endregion

		#region Public Properties

		public bool IsDisposed
		{
			get;
			private set;
		}

		public GamerCollection<NetworkGamer> AllGamers
		{
			get;
			private set;
		}

		public GamerCollection<LocalNetworkGamer> LocalGamers
		{
			get;
			private set;
		}

		public GamerCollection<NetworkGamer> RemoteGamers
		{
			get;
			private set;
		}

		public GamerCollection<NetworkGamer> PreviousGamers
		{
			get;
			private set;
		}

		public bool AllowHostMigration
		{
			get;
			set;
		}

		public bool AllowJoinInProgress
		{
			get;
			set;
		}

		public int BytesPerSecondReceived
		{
			get;
			private set;
		}

		public int BytesPerSecondSent
		{
			get;
			private set;
		}

		public NetworkGamer Host
		{
			get;
			private set;
		}

		public bool IsEveryoneReady
		{
			get
			{
				foreach (NetworkGamer gamer in AllGamers)
				{
					if (!gamer.IsReady)
					{
						return false;
					}
				}
				return true;
			}
		}

		public bool IsHost
		{
			get
			{
				return Host != null && Host.IsLocal;
			}
		}

		public int MaxGamers
		{
			get;
			set;
		}

		public int PrivateGamerSlots
		{
			get;
			set;
		}

		public NetworkSessionProperties SessionProperties
		{
			get;
			private set;
		}

		public NetworkSessionState SessionState
		{
			get;
			private set;
		}

		public NetworkSessionType SessionType
		{
			get;
			private set;
		}

		public TimeSpan SimulatedLatency
		{
			get;
			set;
		}

		public float SimulatedPacketLoss
		{
			get;
			set;
		}

		#endregion

		#region Private Variables

		private int maxLocalGamers;

		private Queue<NetworkEvent> networkEvents = new Queue<NetworkEvent>();

		private NetLink transport;                 // null for local-only sessions; UDP or Steam otherwise
		private bool isHostMachine;
		private NetPeer hostPeer;                  // clients: the connection to the host PC
		private NetworkMachine localMachine;
		private readonly Dictionary<byte, NetworkMachine> machines = new Dictionary<byte, NetworkMachine>();
		private byte nextMachineId = 1;
		private readonly string gameKey = NetConfig.GameKey;
		private readonly uint sessionId = (uint) new Random().Next(1, int.MaxValue);
		private volatile byte[] discoveryReply;
		private byte[] lastPropertiesSent;
		private readonly List<KeyValuePair<NetPeer, long>> closingPeers = new List<KeyValuePair<NetPeer, long>>();
		private bool endQueued;
		private long statsTime;
		private long statsSent, statsReceived;

		#endregion

		#region Private Static Variables

		private static NetworkSessionAction activeAction = null;

		private static NetworkSession activeSession = null;

		#endregion

		#region Public Events

		public event EventHandler<GameStartedEventArgs> GameStarted;

		public event EventHandler<GameEndedEventArgs> GameEnded;

		// XbligPort: like XNA, subscribing to GamerJoined immediately raises it for gamers already in the session
		private EventHandler<GamerJoinedEventArgs> gamerJoined;
		public event EventHandler<GamerJoinedEventArgs> GamerJoined
		{
			add
			{
				gamerJoined += value;
				if (value != null && AllGamers != null)
				{
					foreach (NetworkGamer g in new List<NetworkGamer>(AllGamers))
					{
						value(this, new GamerJoinedEventArgs(g));
					}
				}
			}
			remove { gamerJoined -= value; }
		}

		public event EventHandler<GamerLeftEventArgs> GamerLeft;

		public event EventHandler<HostChangedEventArgs> HostChanged;

		public event EventHandler<NetworkSessionEndedEventArgs> SessionEnded;

#pragma warning disable 0067
		public event EventHandler<WriteLeaderboardsEventArgs> WriteArbitratedLeaderboard;

		public event EventHandler<WriteLeaderboardsEventArgs> WriteUnarbitratedLeaderboard;

		public event EventHandler<WriteLeaderboardsEventArgs> WriteTrueSkill;
#pragma warning restore 0067

		#endregion

		#region Public Static Events

#pragma warning disable 0067
		public static event EventHandler<InviteAcceptedEventArgs> InviteAccepted;
#pragma warning restore 0067

		#endregion

		#region Async Object Type

		internal class NetworkSessionAction : IAsyncResult
		{
			public object AsyncState
			{
				get;
				private set;
			}

			public bool CompletedSynchronously
			{
				get
				{
					return false;
				}
			}

			public bool IsCompleted
			{
				get;
				internal set;
			}

			public WaitHandle AsyncWaitHandle
			{
				get { return done; }
			}

			private readonly ManualResetEvent done = new ManualResetEvent(false);

			public readonly AsyncCallback Callback;

			public readonly int MaxLocalGamers;
			public readonly IEnumerable<SignedInGamer> LocalGamers;
			public readonly int MaxPrivateSlots;
			public readonly NetworkSessionProperties SessionProperties;
			public readonly NetworkSessionType SessionType;
			public int MaxGamers = MaxSupportedGamers;
			public AvailableNetworkSession Target;

			public object Result;
			public Exception Error;

			public NetworkSessionAction(
				object state,
				AsyncCallback callback,
				int maxLocal,
				IEnumerable<SignedInGamer> localGamers,
				int maxPrivateSlots,
				NetworkSessionProperties properties,
				NetworkSessionType type
			) {
				AsyncState = state;
				Callback = callback;
				IsCompleted = false;

				MaxLocalGamers = maxLocal;
				LocalGamers = localGamers;
				MaxPrivateSlots = maxPrivateSlots;
				SessionProperties = properties;
				SessionType = type;
			}

			/// <summary>Do the work on a worker thread, then complete and call back, like XNA.</summary>
			internal void Run(Func<NetworkSessionAction, object> work)
			{
				ThreadPool.QueueUserWorkItem(_ =>
				{
					try
					{
						Result = work(this);
					}
					catch (Exception e)
					{
						Error = e;
						NetConfig.Log("network operation failed: " + e.Message);
					}
					IsCompleted = true;
					done.Set();
					if (Callback != null)
					{
						try
						{
							Callback(this);
						}
						catch (Exception e)
						{
							NetConfig.Log("game callback threw: " + e);
						}
					}
				});
			}
		}

		#endregion

		#region Constructors

		/// <summary>A new session hosted on this PC (networked unless the type is Local).</summary>
		private NetworkSession(
			NetworkSessionProperties properties,
			NetworkSessionType type,
			int maxGamers,
			int privateGamerSlots,
			List<SignedInGamer> localGamers,
			int maxLocal,
			NetLink hostTransport
		) {
			Init(properties ?? new NetworkSessionProperties(), type, maxGamers, privateGamerSlots, maxLocal);

			localMachine = new NetworkMachine(this, 0);
			machines[0] = localMachine;
			foreach (SignedInGamer g in localGamers)
			{
				LocalNetworkGamer lg = new LocalNetworkGamer(g, this, AllocateId(), localMachine);
				AddGamer(lg, false);
			}
			Host = LocalGamers.Count > 0 ? (NetworkGamer) LocalGamers[0] : null;
			SessionState = NetworkSessionState.Lobby;

			transport = hostTransport;
			if (transport != null)
			{
				isHostMachine = true;
				UpdateDiscoveryReply();
				NetTransport udp = transport as NetTransport;
				if (udp != null) udp.QueryHandler = AnswerQuery;
				transport.AcceptNewPeers = true;
				NetConfig.Log("hosting " + gameKey + " (" + type + ") " + (udp != null ? "on UDP port " + udp.Port : "through Steam") + " as " + (Host == null ? "?" : Host.Gamertag));
			}
		}

		/// <summary>A session joined over the network; built from the host's accept message.</summary>
		private NetworkSession(NetLink clientTransport, NetPeer host, BinaryReader r, List<SignedInGamer> localGamers)
		{
			transport = clientTransport;
			hostPeer = host;
			isHostMachine = false;

			byte myMachine = r.ReadByte();
			int myCount = r.ReadByte();
			byte[] myIds = new byte[myCount];
			for (int i = 0; i < myCount; i += 1) myIds[i] = r.ReadByte();

			NetworkSessionType type = (NetworkSessionType) r.ReadByte();
			int maxGamers = r.ReadInt32();
			int privateSlots = r.ReadInt32();
			NetworkSessionState state = (NetworkSessionState) r.ReadByte();
			bool allowJoin = r.ReadBoolean();
			bool allowMigration = r.ReadBoolean();
			byte hostGamerId = r.ReadByte();
			NetworkSessionProperties props = ReadProperties(r);

			Init(props, type, maxGamers, privateSlots, localGamers.Count);
			AllowJoinInProgress = allowJoin;
			AllowHostMigration = allowMigration;
			SessionState = state;

			int count = r.ReadInt32();
			for (int i = 0; i < count; i += 1)
			{
				byte id = r.ReadByte();
				byte machineId = r.ReadByte();
				string tag = r.ReadString();
				bool ready = r.ReadBoolean();
				bool privateSlot = r.ReadBoolean();
				NetworkMachine m = GetMachine(machineId);
				NetworkGamer g;
				int localIndex = Array.IndexOf(myIds, id);
				if (machineId == myMachine && localIndex >= 0 && localIndex < localGamers.Count)
				{
					g = new LocalNetworkGamer(localGamers[localIndex], this, id, m);
					localMachine = m;
				}
				else
				{
					g = new NetworkGamer(this, tag, id, m);
				}
				g.SetReadyFromNetwork(ready);
				g.IsPrivateSlot = privateSlot;
				AddGamer(g, false);
				if (id == hostGamerId)
				{
					Host = g;
					m.Peer = hostPeer;
				}
			}
			if (localMachine == null)
			{
				localMachine = GetMachine(myMachine);
			}
			NetConfig.Log("joined " + gameKey + " hosted by " + (Host == null ? "?" : Host.Gamertag) + " (" + clientTransport.Describe(host) + "); " + AllGamers.Count + " gamer(s)");
		}

		private void Init(NetworkSessionProperties properties, NetworkSessionType type, int maxGamers, int privateSlots, int maxLocal)
		{
			SessionProperties = properties;
			SessionType = type;
			MaxGamers = maxGamers;
			PrivateGamerSlots = privateSlots;
			maxLocalGamers = Math.Max(1, maxLocal);

			LocalGamers = new GamerCollection<LocalNetworkGamer>(new List<LocalNetworkGamer>());
			RemoteGamers = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());
			AllGamers = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());
			PreviousGamers = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());

			AllowHostMigration = false;
			AllowJoinInProgress = false;
			SimulatedLatency = TimeSpan.Zero;
			SimulatedPacketLoss = 0.0f;
			IsDisposed = false;
		}

		#endregion

		#region Gamer Bookkeeping

		private NetworkMachine GetMachine(byte machineId)
		{
			NetworkMachine m;
			if (!machines.TryGetValue(machineId, out m))
			{
				m = new NetworkMachine(this, machineId);
				machines[machineId] = m;
			}
			return m;
		}

		private byte AllocateId()
		{
			for (int id = 0; id < AllGamersId; id += 1)
			{
				bool used = false;
				foreach (NetworkGamer g in AllGamers)
				{
					if (g.Id == id)
					{
						used = true;
						break;
					}
				}
				if (!used) return (byte) id;
			}
			throw new InvalidOperationException("Too many gamers");
		}

		private void AddGamer(NetworkGamer g, bool raiseEvent)
		{
			AllGamers.collection.Add(g);
			if (g is LocalNetworkGamer)
			{
				LocalGamers.collection.Add((LocalNetworkGamer) g);
			}
			else
			{
				RemoteGamers.collection.Add(g);
			}
			if (raiseEvent)
			{
				QueueEvent(new NetworkEvent() { Type = NetworkEventType.GamerJoin, Gamer = g });
			}
		}

		private void RemoveGamer(NetworkGamer g)
		{
			if (g.HasLeftSession) return;
			g.HasLeftSession = true;
			AllGamers.collection.Remove(g);
			RemoteGamers.collection.Remove(g);
			if (g is LocalNetworkGamer) LocalGamers.collection.Remove((LocalNetworkGamer) g);
			if (g.Machine != null) g.Machine.Gamers.collection.Remove(g);
			PreviousGamers.collection.Add(g);
			while (PreviousGamers.collection.Count > MaxPreviousGamers) PreviousGamers.collection.RemoveAt(0);
			QueueEvent(new NetworkEvent() { Type = NetworkEventType.GamerLeave, Gamer = g });
		}

		private void QueueEvent(NetworkEvent evt)
		{
			lock (networkEvents) networkEvents.Enqueue(evt);
		}

		internal void SendNetworkEvent(NetworkEvent evt)
		{
			QueueEvent(evt);
		}

		internal TimeSpan RoundtripTo(NetworkGamer g)
		{
			NetPeer p = isHostMachine ? (g.Machine == null ? null : g.Machine.Peer) : hostPeer;
			return p == null ? TimeSpan.Zero : TimeSpan.FromMilliseconds(p.RttMs);
		}

		private void EndSession(NetworkSessionEndReason reason)
		{
			if (endQueued) return;
			endQueued = true;
			NetConfig.Log("session ended: " + reason);
			QueueEvent(new NetworkEvent() { Type = NetworkEventType.StateChange, State = NetworkSessionState.Ended, Reason = reason });
		}

		#endregion

		#region Public Methods

		public void Dispose()
		{
			if (IsDisposed)
			{
				return;
			}
			IsDisposed = true;

			if (transport != null)
			{
				try
				{
					List<NetPeer> peers = transport.Peers;
					byte[] bye = isHostMachine
						? new byte[] { MEnd, (byte) NetworkSessionEndReason.HostEndedSession }
						: new byte[] { MBye };
					foreach (NetPeer p in peers) transport.SendReliable(p, bye);
					long until = transport.Now + 300;
					while (transport.Now < until)
					{
						bool all = true;
						foreach (NetPeer p in peers) if (!p.Dead && !transport.IsFlushed(p)) all = false;
						if (all) break;
						Thread.Sleep(5);
					}
					foreach (NetPeer p in peers) transport.Disconnect(p, true);
				}
				catch (Exception e)
				{
					NetConfig.Log("leaving session: " + e.Message);
				}
				transport.Dispose();
				transport = null;
			}

			foreach (LocalNetworkGamer gamer in LocalGamers)
			{
				lock (gamer.packetQueue) gamer.packetQueue.Clear();
			}
			if (activeSession == this)
			{
				activeSession = null;
			}
		}

		public void Update()
		{
			if (IsDisposed)
			{
				throw new ObjectDisposedException("this");
			}

			if (transport != null)
			{
				PumpNetwork();
			}

			while (true)
			{
				NetworkEvent evt;
				lock (networkEvents)
				{
					if (networkEvents.Count == 0) break;
					evt = networkEvents.Dequeue();
				}

				if (evt.Type == NetworkEventType.PacketSend)
				{
					LocalNetworkGamer target = evt.Gamer as LocalNetworkGamer;
					if (target != null)
					{
						target.Deliver(evt.Sender ?? evt.Gamer, evt.Packet);
					}
				}
				else if (evt.Type == NetworkEventType.GamerJoin)
				{
					if (gamerJoined != null)
					{
						gamerJoined(this, new GamerJoinedEventArgs(evt.Gamer));
					}
				}
				else if (evt.Type == NetworkEventType.GamerLeave)
				{
					if (GamerLeft != null)
					{
						GamerLeft(this, new GamerLeftEventArgs(evt.Gamer));
					}
				}
				else if (evt.Type == NetworkEventType.HostChange)
				{
					NetworkGamer old = Host;
					Host = evt.Gamer;
					if (HostChanged != null)
					{
						HostChanged(this, new HostChangedEventArgs(old, evt.Gamer));
					}
				}
				else if (evt.Type == NetworkEventType.StateChange)
				{
					SessionState = evt.State;
					if (evt.State == NetworkSessionState.Playing)
					{
						if (GameStarted != null)
						{
							GameStarted(this, new GameStartedEventArgs());
						}
					}
					else if (evt.State == NetworkSessionState.Lobby)
					{
						if (GameEnded != null)
						{
							GameEnded(this, new GameEndedEventArgs());
						}
					}
					else
					{
						if (SessionEnded != null)
						{
							SessionEnded(this, new NetworkSessionEndedEventArgs(evt.Reason));
						}
					}
				}
			}
		}

		public void AddLocalGamer(SignedInGamer gamer)
		{
			if (LocalGamers.Count >= maxLocalGamers)
			{
				throw new InvalidOperationException("LocalGamer max limit!");
			}
			if (transport != null && !isHostMachine)
			{
				throw new InvalidOperationException("Adding local gamers after joining is not supported.");
			}
			LocalNetworkGamer adding = new LocalNetworkGamer(gamer, this, AllocateId(), localMachine);
			AddGamer(adding, true);
			if (transport != null)
			{
				byte[] msg = GamerJoinedMessage(adding);
				foreach (NetworkMachine m in machines.Values) if (m.Peer != null) transport.SendReliable(m.Peer, msg);
			}
		}

		public NetworkGamer FindGamerById(byte gameId)
		{
			foreach (NetworkGamer g in AllGamers)
			{
				if (g.Id == gameId)
				{
					return g;
				}
			}
			return null;
		}

		public void ResetReady()
		{
			if (IsDisposed)
			{
				throw new ObjectDisposedException("this");
			}
			if (!IsHost)
			{
				throw new InvalidOperationException("This NetworkSession is not the host");
			}

			foreach (NetworkGamer gamer in AllGamers)
			{
				gamer.SetReadyFromNetwork(false);
			}
			BroadcastFromHost(new byte[] { MResetReady }, null);
		}

		public void StartGame()
		{
			if (IsDisposed)
			{
				throw new ObjectDisposedException("this");
			}
			if (!IsHost)
			{
				throw new InvalidOperationException("This NetworkSession is not the host");
			}
			if (SessionState != NetworkSessionState.Lobby)
			{
				throw new InvalidOperationException("NetworkSession is not Lobby");
			}
			SetStateAsHost(NetworkSessionState.Playing);
		}

		public void EndGame()
		{
			if (IsDisposed)
			{
				throw new ObjectDisposedException("this");
			}
			if (!IsHost)
			{
				throw new InvalidOperationException("This NetworkSession is not the host");
			}
			if (SessionState != NetworkSessionState.Playing)
			{
				throw new InvalidOperationException("NetworkSession is not Playing");
			}
			SetStateAsHost(NetworkSessionState.Lobby);
		}

		private void SetStateAsHost(NetworkSessionState state)
		{
			SessionState = state;
			QueueEvent(new NetworkEvent() { Type = NetworkEventType.StateChange, State = state });
			BroadcastFromHost(new byte[] { MState, (byte) state }, null);
		}

		#endregion

		#region Sending

		/// <summary>LocalNetworkGamer.SendData: recipient null means every gamer in the session (including local ones).</summary>
		internal void SendGameData(LocalNetworkGamer sender, byte[] data, SendDataOptions options, NetworkGamer recipient)
		{
			if (IsDisposed)
			{
				throw new ObjectDisposedException("NetworkSession");
			}

			// gamers on this PC
			if (recipient == null)
			{
				foreach (LocalNetworkGamer g in LocalGamers)
				{
					QueueEvent(new NetworkEvent() { Type = NetworkEventType.PacketSend, Gamer = g, Packet = data, Sender = sender, Reliable = options });
				}
			}
			else if (recipient.IsLocal)
			{
				QueueEvent(new NetworkEvent() { Type = NetworkEventType.PacketSend, Gamer = recipient, Packet = data, Sender = sender, Reliable = options });
				return;
			}

			if (transport == null)
			{
				return;
			}

			byte[] msg = new byte[4 + data.Length];
			msg[0] = MData;
			msg[1] = sender.Id;
			msg[2] = recipient == null ? AllGamersId : recipient.Id;
			msg[3] = (byte) options;
			Buffer.BlockCopy(data, 0, msg, 4, data.Length);

			if (isHostMachine)
			{
				if (recipient == null)
				{
					foreach (NetworkMachine m in machines.Values)
					{
						if (m.Peer != null) Send(m.Peer, msg, options);
					}
				}
				else if (recipient.Machine != null && recipient.Machine.Peer != null)
				{
					Send(recipient.Machine.Peer, msg, options);
				}
			}
			else if (hostPeer != null)
			{
				Send(hostPeer, msg, options);
			}
		}

		private void Send(NetPeer p, byte[] msg, SendDataOptions options)
		{
			if ((options & SendDataOptions.Reliable) != 0)
			{
				transport.SendReliable(p, msg);
			}
			else
			{
				transport.SendUnreliable(p, msg, (options & SendDataOptions.InOrder) != 0);
			}
		}

		/// <summary>Host: send a control message to every other PC except one; client: send it to the host.</summary>
		private void BroadcastFromHost(byte[] msg, NetPeer except)
		{
			if (transport == null) return;
			if (isHostMachine)
			{
				foreach (NetworkMachine m in machines.Values)
				{
					if (m.Peer != null && m.Peer != except) transport.SendReliable(m.Peer, msg);
				}
			}
		}

		internal void OnLocalReadyChanged(NetworkGamer g)
		{
			if (transport == null || IsDisposed) return;
			byte[] msg = new byte[] { MReady, g.Id, (byte) (g.IsReady ? 1 : 0) };
			if (isHostMachine) BroadcastFromHost(msg, null);
			else if (hostPeer != null) transport.SendReliable(hostPeer, msg);
		}

		internal void RemoveMachine(NetworkMachine m)
		{
			if (!IsHost)
			{
				throw new InvalidOperationException("Only the host can remove machines.");
			}
			if (m == localMachine)
			{
				throw new InvalidOperationException("The host cannot remove itself.");
			}
			if (m.Peer != null && transport != null)
			{
				transport.SendReliable(m.Peer, new byte[] { MEnd, (byte) NetworkSessionEndReason.RemovedByHost });
				lock (closingPeers) closingPeers.Add(new KeyValuePair<NetPeer, long>(m.Peer, transport.Now + 1000));
			}
			DropMachine(m);
		}

		#endregion

		#region Receiving

		private void PumpNetwork()
		{
			NetIncoming inc;
			while (transport != null && transport.Inbox.TryDequeue(out inc))
			{
				if (inc.Data.Length == 0) continue;
				try
				{
					if (isHostMachine) HandleAsHost(inc.Peer, inc.Data);
					else if (inc.Peer == hostPeer) HandleAsClient(inc.Data);
				}
				catch (Exception e)
				{
					NetConfig.Log("bad message from " + transport.Describe(inc.Peer) + ": " + e.Message);
				}
			}

			NetPeer dead;
			while (transport != null && transport.DeadPeers.TryDequeue(out dead))
			{
				if (isHostMachine)
				{
					NetworkMachine m = dead.Tag as NetworkMachine;
					if (m != null && machines.ContainsKey(m.MachineId))
					{
						NetConfig.Log("lost connection to " + transport.Describe(dead));
						DropMachine(m);
					}
				}
				else if (dead == hostPeer)
				{
					EndSession(dead.DeadReason == NetworkSessionEndReason.Disconnected ? NetworkSessionEndReason.Disconnected : dead.DeadReason);
				}
			}

			if (transport == null) return;

			lock (closingPeers)
			{
				for (int i = closingPeers.Count - 1; i >= 0; i -= 1)
				{
					NetPeer p = closingPeers[i].Key;
					if (p.Dead || transport.IsFlushed(p) || transport.Now > closingPeers[i].Value)
					{
						transport.Disconnect(p, true);
						closingPeers.RemoveAt(i);
					}
				}
			}

			if (isHostMachine)
			{
				// SessionProperties may be changed by the host at any time
				byte[] props = PropertiesBytes(SessionProperties);
				if (lastPropertiesSent == null || !Same(props, lastPropertiesSent))
				{
					if (lastPropertiesSent != null)
					{
						byte[] msg = new byte[props.Length + 1];
						msg[0] = MProperties;
						Buffer.BlockCopy(props, 0, msg, 1, props.Length);
						BroadcastFromHost(msg, null);
					}
					lastPropertiesSent = props;
				}
				UpdateDiscoveryReply();
			}

			long now = transport.Now;
			if (now - statsTime >= 1000)
			{
				long sent = 0, received = 0;
				foreach (NetPeer p in transport.Peers)
				{
					sent += p.BytesSent;
					received += p.BytesReceived;
				}
				double secs = Math.Max(0.001, (now - statsTime) / 1000.0);
				BytesPerSecondSent = (int) Math.Max(0, (sent - statsSent) / secs);
				BytesPerSecondReceived = (int) Math.Max(0, (received - statsReceived) / secs);
				statsSent = sent;
				statsReceived = received;
				statsTime = now;
			}
		}

		private void DeliverData(NetworkGamer sender, byte recipientId, byte[] msg)
		{
			byte[] payload = new byte[msg.Length - 4];
			Buffer.BlockCopy(msg, 4, payload, 0, payload.Length);
			if (recipientId == AllGamersId)
			{
				foreach (LocalNetworkGamer g in LocalGamers) g.Deliver(sender, payload);
			}
			else
			{
				LocalNetworkGamer g = FindGamerById(recipientId) as LocalNetworkGamer;
				if (g != null) g.Deliver(sender, payload);
			}
		}

		private void HandleAsHost(NetPeer from, byte[] msg)
		{
			NetworkMachine fromMachine = from.Tag as NetworkMachine;
			switch (msg[0])
			{
				case MJoinRequest:
					if (fromMachine == null) HandleJoinRequest(from, msg);
					break;

				case MData:
				{
					if (fromMachine == null || msg.Length < 4) return;
					NetworkGamer sender = FindGamerById(msg[1]);
					if (sender == null || sender.Machine != fromMachine) return;
					byte rid = msg[2];
					SendDataOptions options = (SendDataOptions) msg[3];
					if (rid == AllGamersId)
					{
						DeliverData(sender, rid, msg);
						foreach (NetworkMachine m in machines.Values)
						{
							if (m.Peer != null && m.Peer != from) Send(m.Peer, msg, options);
						}
					}
					else
					{
						NetworkGamer target = FindGamerById(rid);
						if (target == null) return;
						if (target.IsLocal) DeliverData(sender, rid, msg);
						else if (target.Machine != null && target.Machine.Peer != null && target.Machine.Peer != from) Send(target.Machine.Peer, msg, options);
					}
					break;
				}

				case MReady:
				{
					if (fromMachine == null) return;
					NetworkGamer g = FindGamerById(msg[1]);
					if (g == null || g.Machine != fromMachine) return;
					g.SetReadyFromNetwork(msg[2] != 0);
					BroadcastFromHost(msg, from);
					break;
				}

				case MBye:
					if (fromMachine != null)
					{
						NetConfig.Log("player PC " + transport.Describe(from) + " left");
						DropMachine(fromMachine);
						transport.Disconnect(from, false);
					}
					break;
			}
		}

		private void HandleJoinRequest(NetPeer from, byte[] msg)
		{
			BinaryReader r = new BinaryReader(new MemoryStream(msg, 1, msg.Length - 1));
			string key = r.ReadString();
			int protocol = r.ReadInt32();
			int count = r.ReadByte();
			List<string> tags = new List<string>();
			for (int i = 0; i < count; i += 1) tags.Add(r.ReadString());

			NetworkSessionJoinError? error = null;
			if (key != gameKey || protocol != NetConfig.ProtocolVersion) error = NetworkSessionJoinError.SessionNotFound;
			else if (SessionState == NetworkSessionState.Ended) error = NetworkSessionJoinError.SessionNotFound;
			else if (SessionState == NetworkSessionState.Playing && !AllowJoinInProgress) error = NetworkSessionJoinError.SessionNotJoinable;
			else if (AllGamers.Count + count > MaxGamers || count == 0) error = NetworkSessionJoinError.SessionFull;
			if (error != null)
			{
				NetConfig.Log("refused join from " + transport.Describe(from) + ": " + error.Value);
				transport.SendReliable(from, new byte[] { MJoinDeny, (byte) error.Value });
				lock (closingPeers) closingPeers.Add(new KeyValuePair<NetPeer, long>(from, transport.Now + 1000));
				return;
			}

			byte machineId = nextMachineId++;
			if (nextMachineId == 0) nextMachineId = 1;
			NetworkMachine m = GetMachine(machineId);
			m.Peer = from;
			from.Tag = m;
			List<NetworkGamer> added = new List<NetworkGamer>();
			foreach (string tag in tags)
			{
				NetworkGamer g = new NetworkGamer(this, UniqueTag(tag), AllocateId(), m);
				AddGamer(g, true);
				added.Add(g);
			}

			// tell the new PC about the session, then everyone else about the new gamers
			MemoryStream ms = new MemoryStream();
			BinaryWriter w = new BinaryWriter(ms);
			w.Write(MJoinAccept);
			w.Write(machineId);
			w.Write((byte) added.Count);
			foreach (NetworkGamer g in added) w.Write(g.Id);
			w.Write((byte) SessionType);
			w.Write(MaxGamers);
			w.Write(PrivateGamerSlots);
			w.Write((byte) SessionState);
			w.Write(AllowJoinInProgress);
			w.Write(AllowHostMigration);
			w.Write(Host == null ? AllGamersId : Host.Id);
			WriteProperties(w, SessionProperties);
			w.Write(AllGamers.Count);
			foreach (NetworkGamer g in AllGamers)
			{
				w.Write(g.Id);
				w.Write(g.Machine == null ? (byte) 0 : g.Machine.MachineId);
				w.Write(g.Gamertag ?? "");
				w.Write(g.IsReady);
				w.Write(g.IsPrivateSlot);
			}
			w.Flush();
			transport.SendReliable(from, ms.ToArray());

			foreach (NetworkGamer g in added)
			{
				BroadcastFromHost(GamerJoinedMessage(g), from);
			}
			NetConfig.Log("player PC " + transport.Describe(from) + " joined: " + string.Join(", ", tags.ToArray()));
		}

		/// <summary>Two players with the same name would be confusing; number the second one.</summary>
		private string UniqueTag(string tag)
		{
			string t = string.IsNullOrEmpty(tag) ? "Player" : tag;
			string candidate = t;
			for (int n = 2; ; n += 1)
			{
				bool used = false;
				foreach (NetworkGamer g in AllGamers)
				{
					if (g.Gamertag == candidate)
					{
						used = true;
						break;
					}
				}
				if (!used) return candidate;
				candidate = t + " (" + n + ")";
			}
		}

		private byte[] GamerJoinedMessage(NetworkGamer g)
		{
			MemoryStream ms = new MemoryStream();
			BinaryWriter w = new BinaryWriter(ms);
			w.Write(MGamerJoined);
			w.Write(g.Id);
			w.Write(g.Machine == null ? (byte) 0 : g.Machine.MachineId);
			w.Write(g.Gamertag ?? "");
			w.Flush();
			return ms.ToArray();
		}

		private void DropMachine(NetworkMachine m)
		{
			machines.Remove(m.MachineId);
			foreach (NetworkGamer g in new List<NetworkGamer>(m.Gamers))
			{
				RemoveGamer(g);
				BroadcastFromHost(new byte[] { MGamerLeft, g.Id }, m.Peer);
			}
			if (m.Peer != null) m.Peer.Tag = null;
		}

		private void HandleAsClient(byte[] msg)
		{
			switch (msg[0])
			{
				case MData:
				{
					if (msg.Length < 4) return;
					NetworkGamer sender = FindGamerById(msg[1]);
					if (sender == null) return;
					DeliverData(sender, msg[2], msg);
					break;
				}
				case MGamerJoined:
				{
					BinaryReader r = new BinaryReader(new MemoryStream(msg, 1, msg.Length - 1));
					byte id = r.ReadByte();
					byte machineId = r.ReadByte();
					string tag = r.ReadString();
					if (FindGamerById(id) != null) return;
					NetworkMachine m = GetMachine(machineId);
					AddGamer(new NetworkGamer(this, tag, id, m), true);
					break;
				}
				case MGamerLeft:
				{
					NetworkGamer g = FindGamerById(msg[1]);
					if (g != null && !g.IsLocal) RemoveGamer(g);
					break;
				}
				case MState:
					QueueEvent(new NetworkEvent() { Type = NetworkEventType.StateChange, State = (NetworkSessionState) msg[1] });
					break;
				case MReady:
				{
					NetworkGamer g = FindGamerById(msg[1]);
					if (g != null && !g.IsLocal) g.SetReadyFromNetwork(msg[2] != 0);
					break;
				}
				case MResetReady:
					foreach (NetworkGamer g in AllGamers) g.SetReadyFromNetwork(false);
					break;
				case MProperties:
				{
					BinaryReader r = new BinaryReader(new MemoryStream(msg, 1, msg.Length - 1));
					NetworkSessionProperties p = ReadProperties(r);
					for (int i = 0; i < p.Count; i += 1) SessionProperties[i] = p[i];
					break;
				}
				case MEnd:
					EndSession((NetworkSessionEndReason) msg[1]);
					break;
			}
		}

		#endregion

		#region Discovery

		private static byte[] QueryBytes(string key, NetworkSessionType type)
		{
			MemoryStream ms = new MemoryStream();
			BinaryWriter w = new BinaryWriter(ms);
			w.Write(key);
			w.Write((byte) type);
			w.Write(NetConfig.ProtocolVersion);
			w.Flush();
			return ms.ToArray();
		}

		private void UpdateDiscoveryReply()
		{
			bool open = SessionState == NetworkSessionState.Lobby || (SessionState == NetworkSessionState.Playing && AllowJoinInProgress);
			int openSlots = MaxGamers - AllGamers.Count;
			if (!open || openSlots <= 0 || IsDisposed)
			{
				discoveryReply = null;
				if (transport != null) transport.Publish(null);
				return;
			}
			MemoryStream ms = new MemoryStream();
			BinaryWriter w = new BinaryWriter(ms);
			w.Write(gameKey);
			w.Write((byte) SessionType);
			w.Write(sessionId);
			w.Write(Host == null ? "" : (Host.Gamertag ?? ""));
			w.Write(AllGamers.Count);
			w.Write(MaxGamers);
			int openPrivate = Math.Max(0, Math.Min(PrivateGamerSlots, openSlots));
			w.Write(openPrivate);
			w.Write(openSlots - openPrivate);
			WriteProperties(w, SessionProperties);
			w.Flush();
			discoveryReply = ms.ToArray();
			if (transport != null) transport.Publish(discoveryReply);
		}

		// network thread
		private byte[] AnswerQuery(byte[] query)
		{
			try
			{
				BinaryReader r = new BinaryReader(new MemoryStream(query));
				string key = r.ReadString();
				NetworkSessionType type = (NetworkSessionType) r.ReadByte();
				int protocol = r.ReadInt32();
				if (key != gameKey || protocol != NetConfig.ProtocolVersion) return null;
				if (!SameKind(type, SessionType)) return null;
				return discoveryReply;
			}
			catch
			{
				return null;
			}
		}

		/// <summary>System Link and online games are both found by searching (LAN broadcast or JoinAddress).</summary>
		private static bool SameKind(NetworkSessionType a, NetworkSessionType b)
		{
			if (a == b) return true;
			bool aNet = a == NetworkSessionType.SystemLink || a == NetworkSessionType.PlayerMatch || a == NetworkSessionType.Ranked;
			bool bNet = b == NetworkSessionType.SystemLink || b == NetworkSessionType.PlayerMatch || b == NetworkSessionType.Ranked;
			return aNet && bNet && (a == NetworkSessionType.Ranked) == (b == NetworkSessionType.Ranked);
		}

		private static List<AvailableNetworkSession> Search(NetworkSessionType type, NetworkSessionProperties search)
		{
			List<AvailableNetworkSession> found = new List<AvailableNetworkSession>();
			string key = NetConfig.GameKey;
			HashSet<uint> seen = new HashSet<uint>();

			// Steam lobbies (Mode=Steam)
			if (NetConfig.UseSteam && SteamLink.EnsureInit())
			{
				foreach (KeyValuePair<ulong[], byte[]> lobby in SteamLink.FindLobbies(key))
				{
					AvailableNetworkSession s = ParseSessionInfo(lobby.Value, key, type, search, seen);
					if (s == null) continue;
					s.SteamHost = lobby.Key[0];
					s.SteamLobby = lobby.Key[1];
					found.Add(s);
					NetConfig.Log("found Steam game hosted by " + s.HostGamertag + " (" + s.CurrentGamerCount + " players)");
				}
			}

			// this network (and JoinAddress)
			using (NetTransport t = new NetTransport(0))
			{
				byte[] q = QueryBytes(key, type);
				List<IPEndPoint> targets = NetTransport.SearchTargets(NetConfig.Port);
				for (int round = 0; round < 3; round += 1)
				{
					foreach (IPEndPoint ep in targets) t.SendQuery(ep, q);
					Thread.Sleep(round == 2 ? 600 : 300);
					KeyValuePair<IPEndPoint, byte[]> reply;
					while (t.QueryReplies.TryDequeue(out reply))
					{
						AvailableNetworkSession s = ParseSessionInfo(reply.Value, key, type, search, seen);
						if (s == null) continue;
						s.EndPoint = reply.Key;
						found.Add(s);
						NetConfig.Log("found game hosted by " + s.HostGamertag + " at " + reply.Key + " (" + s.CurrentGamerCount + "/" + s.MaxGamers + ")");
					}
				}
			}
			if (found.Count == 0) NetConfig.Log("search found no " + type + " games");
			return found;
		}

		/// <summary>Reads a host's session info (discovery reply / Steam lobby data); null if it doesn't match.</summary>
		private static AvailableNetworkSession ParseSessionInfo(byte[] info, string key, NetworkSessionType type, NetworkSessionProperties search, HashSet<uint> seen)
		{
			try
			{
				BinaryReader r = new BinaryReader(new MemoryStream(info));
				if (r.ReadString() != key) return null;
				NetworkSessionType st = (NetworkSessionType) r.ReadByte();
				uint id = r.ReadUInt32();
				string hostTag = r.ReadString();
				int gamers = r.ReadInt32();
				int max = r.ReadInt32();
				int openPrivate = r.ReadInt32();
				int openPublic = r.ReadInt32();
				NetworkSessionProperties props = ReadProperties(r);
				if (type != st && !SameKind(type, st)) return null;
				if (seen != null && !seen.Add(id)) return null;
				if (search != null)
				{
					for (int i = 0; i < search.Count; i += 1)
					{
						if (search[i].HasValue && props[i] != search[i]) return null;
					}
				}
				AvailableNetworkSession s = new AvailableNetworkSession(gamers, hostTag, openPrivate, openPublic, props, new QualityOfService());
				s.SessionType = st;
				s.MaxGamers = max;
				return s;
			}
			catch
			{
				return null;
			}
		}

		#endregion

		#region Wire Helpers

		private static void WriteProperties(BinaryWriter w, NetworkSessionProperties p)
		{
			int n = p == null ? 0 : p.Count;
			w.Write((byte) n);
			for (int i = 0; i < n; i += 1)
			{
				int? v = p[i];
				w.Write(v.HasValue);
				w.Write(v.HasValue ? v.Value : 0);
			}
		}

		private static NetworkSessionProperties ReadProperties(BinaryReader r)
		{
			NetworkSessionProperties p = new NetworkSessionProperties();
			int n = r.ReadByte();
			for (int i = 0; i < n; i += 1)
			{
				bool has = r.ReadBoolean();
				int v = r.ReadInt32();
				p[i] = has ? (int?) v : null;
			}
			return p;
		}

		private static byte[] PropertiesBytes(NetworkSessionProperties p)
		{
			MemoryStream ms = new MemoryStream();
			BinaryWriter w = new BinaryWriter(ms);
			WriteProperties(w, p);
			w.Flush();
			return ms.ToArray();
		}

		private static bool Same(byte[] a, byte[] b)
		{
			if (a.Length != b.Length) return false;
			for (int i = 0; i < a.Length; i += 1) if (a[i] != b[i]) return false;
			return true;
		}

		private static bool IsNetworked(NetworkSessionType type)
		{
			return type == NetworkSessionType.SystemLink || type == NetworkSessionType.PlayerMatch || type == NetworkSessionType.Ranked;
		}

		/// <summary>The signed-in gamers that take part: the ones given, or those with a controller, up to maxLocal.</summary>
		private static List<SignedInGamer> PickLocalGamers(int maxLocal, IEnumerable<SignedInGamer> given)
		{
			List<SignedInGamer> list = new List<SignedInGamer>();
			if (given != null)
			{
				foreach (SignedInGamer g in given) if (g != null) list.Add(g);
				return list;
			}
			foreach (SignedInGamer g in Gamer.SignedInGamers)
			{
				if (list.Count >= maxLocal) break;
				if (g.IsGuest) continue;
				if (Gamer.SignedInGamers[g.PlayerIndex] == null) continue; // no controller for this player
				list.Add(g);
			}
			return list;
		}

		private static void CheckIdle()
		{
			if (activeAction != null)
			{
				throw new InvalidOperationException("Another network operation is in progress.");
			}
			if (activeSession != null && !activeSession.IsDisposed)
			{
				throw new InvalidOperationException("Dispose the current NetworkSession first.");
			}
		}

		private static void Wait(IAsyncResult result)
		{
			while (!result.IsCompleted)
			{
				Thread.Sleep(1);
			}
		}

		private static NetworkSessionAction Finish(IAsyncResult result)
		{
			NetworkSessionAction action = result as NetworkSessionAction;
			if (action == null || action != activeAction)
			{
				throw new ArgumentException("result");
			}
			Wait(action);
			activeAction = null;
			if (action.Error != null)
			{
				if (action.Error is NetworkException) throw action.Error;
				throw new NetworkException(action.Error.Message, action.Error);
			}
			return action;
		}

		#endregion

		#region Public Static Create Methods

		public static NetworkSession Create(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			int maxGamers
		) {
			IAsyncResult result = BeginCreate(sessionType, maxLocalGamers, maxGamers, null, null);
			Wait(result);
			return EndCreate(result);
		}

		public static NetworkSession Create(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			int maxGamers,
			int privateGamerSlots,
			NetworkSessionProperties sessionProperties
		) {
			IAsyncResult result = BeginCreate(sessionType, maxLocalGamers, maxGamers, privateGamerSlots, sessionProperties, null, null);
			Wait(result);
			return EndCreate(result);
		}

		public static NetworkSession Create(
			NetworkSessionType sessionType,
			IEnumerable<SignedInGamer> localGamers,
			int maxGamers,
			int privateGamerSlots,
			NetworkSessionProperties sessionProperties
		) {
			IAsyncResult result = BeginCreate(sessionType, localGamers, maxGamers, privateGamerSlots, sessionProperties, null, null);
			Wait(result);
			return EndCreate(result);
		}

		public static IAsyncResult BeginCreate(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			int maxGamers,
			AsyncCallback callback,
			object asyncState
		) {
			return BeginCreate(sessionType, maxLocalGamers, maxGamers, 0, null, callback, asyncState);
		}

		public static IAsyncResult BeginCreate(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			int maxGamers,
			int privateGamerSlots,
			NetworkSessionProperties sessionProperties,
			AsyncCallback callback,
			object asyncState
		) {
			if (maxLocalGamers < 1 || maxLocalGamers > 4)
			{
				throw new ArgumentOutOfRangeException("maxLocalGamers");
			}
			if (privateGamerSlots < 0 || privateGamerSlots > maxGamers)
			{
				throw new ArgumentOutOfRangeException("privateGamerSlots");
			}
			return StartCreate(sessionType, maxLocalGamers, null, maxGamers, privateGamerSlots, sessionProperties, callback, asyncState);
		}

		public static IAsyncResult BeginCreate(
			NetworkSessionType sessionType,
			IEnumerable<SignedInGamer> localGamers,
			int maxGamers,
			int privateGamerSlots,
			NetworkSessionProperties sessionProperties,
			AsyncCallback callback,
			object asyncState
		) {
			if (privateGamerSlots < 0 || privateGamerSlots > maxGamers)
			{
				throw new ArgumentOutOfRangeException("privateGamerSlots");
			}
			int count = 0;
			if (localGamers != null) foreach (SignedInGamer g in localGamers) count += 1;
			return StartCreate(sessionType, Math.Max(1, count), localGamers, maxGamers, privateGamerSlots, sessionProperties, callback, asyncState);
		}

		private static IAsyncResult StartCreate(
			NetworkSessionType sessionType,
			int maxLocal,
			IEnumerable<SignedInGamer> localGamers,
			int maxGamers,
			int privateGamerSlots,
			NetworkSessionProperties sessionProperties,
			AsyncCallback callback,
			object asyncState
		) {
			CheckIdle();
			NetworkSessionAction action = new NetworkSessionAction(
				asyncState,
				callback,
				maxLocal,
				localGamers,
				privateGamerSlots,
				sessionProperties,
				sessionType
			);
			action.MaxGamers = Math.Max(1, Math.Min(MaxSupportedGamers, maxGamers));
			activeAction = action;
			action.Run(a =>
			{
				List<SignedInGamer> locals = PickLocalGamers(a.MaxLocalGamers, a.LocalGamers);
				NetLink t = null;
				if (IsNetworked(a.SessionType))
				{
					if (NetConfig.UseSteam && SteamLink.EnsureInit())
					{
						try
						{
							t = SteamLink.CreateHost(a.MaxGamers);
						}
						catch (Exception e)
						{
							NetConfig.Log("Steam hosting failed (" + e.Message + "); hosting on the local network instead");
						}
					}
					if (t == null) t = new NetTransport(NetConfig.Port);
				}
				return new NetworkSession(a.SessionProperties, a.SessionType, a.MaxGamers, a.MaxPrivateSlots, locals, a.MaxLocalGamers, t);
			});
			return action;
		}

		public static NetworkSession EndCreate(IAsyncResult result)
		{
			NetworkSessionAction action = Finish(result);
			activeSession = (NetworkSession) action.Result;
			return activeSession;
		}

		#endregion

		#region Public Static Find Methods

		public static AvailableNetworkSessionCollection Find(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			NetworkSessionProperties searchProperties
		) {
			IAsyncResult result = BeginFind(sessionType, maxLocalGamers, searchProperties, null, null);
			Wait(result);
			return EndFind(result);
		}

		public static AvailableNetworkSessionCollection Find(
			NetworkSessionType sessionType,
			IEnumerable<SignedInGamer> localGamers,
			NetworkSessionProperties searchProperties
		) {
			IAsyncResult result = BeginFind(sessionType, localGamers, searchProperties, null, null);
			Wait(result);
			return EndFind(result);
		}

		public static IAsyncResult BeginFind(
			NetworkSessionType sessionType,
			int maxLocalGamers,
			NetworkSessionProperties searchProperties,
			AsyncCallback callback,
			object asyncState
		) {
			if (sessionType == NetworkSessionType.Local)
			{
				throw new ArgumentException("sessionType");
			}
			if (maxLocalGamers < 1 || maxLocalGamers > 4)
			{
				throw new ArgumentOutOfRangeException("maxLocalGamers");
			}
			return StartFind(sessionType, maxLocalGamers, null, searchProperties, callback, asyncState);
		}

		public static IAsyncResult BeginFind(
			NetworkSessionType sessionType,
			IEnumerable<SignedInGamer> localGamers,
			NetworkSessionProperties searchProperties,
			AsyncCallback callback,
			object asyncState
		) {
			if (sessionType == NetworkSessionType.Local)
			{
				throw new ArgumentException("sessionType");
			}
			int locals = 0;
			if (localGamers != null) foreach (SignedInGamer gamer in localGamers) locals += 1;
			return StartFind(sessionType, Math.Max(1, locals), localGamers, searchProperties, callback, asyncState);
		}

		private static IAsyncResult StartFind(
			NetworkSessionType sessionType,
			int maxLocal,
			IEnumerable<SignedInGamer> localGamers,
			NetworkSessionProperties searchProperties,
			AsyncCallback callback,
			object asyncState
		) {
			if (activeAction != null)
			{
				throw new InvalidOperationException("Another network operation is in progress.");
			}
			NetworkSessionAction action = new NetworkSessionAction(
				asyncState,
				callback,
				maxLocal,
				localGamers,
				0,
				searchProperties,
				sessionType
			);
			activeAction = action;
			action.Run(a => Search(a.SessionType, a.SessionProperties));
			return action;
		}

		public static AvailableNetworkSessionCollection EndFind(IAsyncResult result)
		{
			NetworkSessionAction action = Finish(result);
			return new AvailableNetworkSessionCollection((List<AvailableNetworkSession>) action.Result);
		}

		#endregion

		#region Public Static Join Methods

		public static NetworkSession Join(
			AvailableNetworkSession availableSession
		) {
			IAsyncResult result = BeginJoin(availableSession, null, null);
			Wait(result);
			return EndJoin(result);
		}

		public static IAsyncResult BeginJoin(
			AvailableNetworkSession availableSession,
			AsyncCallback callback,
			object asyncState
		) {
			if (availableSession == null)
			{
				throw new ArgumentNullException("availableSession");
			}
			CheckIdle();

			NetworkSessionAction action = new NetworkSessionAction(
				asyncState,
				callback,
				4,
				null,
				0,
				null,
				availableSession.SessionType
			);
			action.Target = availableSession;
			activeAction = action;
			action.Run(a => JoinWork(a.Target, PickLocalGamers(1, null)));
			return action;
		}

		private static NetworkSession JoinWork(AvailableNetworkSession target, List<SignedInGamer> locals)
		{
			if (target.EndPoint == null && target.SteamHost == 0)
			{
				throw new NetworkSessionJoinException("The session is no longer available.", NetworkSessionJoinError.SessionNotFound);
			}
			NetLink t;
			NetPeer host;
			if (target.SteamHost != 0)
			{
				SteamLink sl = SteamLink.CreateClient();
				host = sl.Connect(target.SteamHost);
				t = sl;
			}
			else
			{
				NetTransport udp = new NetTransport(0);
				host = udp.Connect(target.EndPoint);
				t = udp;
			}
			bool ok = false;
			try
			{
				MemoryStream ms = new MemoryStream();
				BinaryWriter w = new BinaryWriter(ms);
				w.Write(MJoinRequest);
				w.Write(NetConfig.GameKey);
				w.Write(NetConfig.ProtocolVersion);
				w.Write((byte) locals.Count);
				foreach (SignedInGamer g in locals) w.Write(g.Gamertag ?? "Player");
				w.Flush();
				t.SendReliable(host, ms.ToArray());
				NetConfig.Log("joining game at " + t.Describe(host) + " ...");

				long until = t.Now + 10000;
				while (t.Now < until)
				{
					if (host.Dead)
					{
						break;
					}
					NetIncoming inc;
					if (!t.Inbox.TryPeek(out inc))
					{
						Thread.Sleep(5);
						continue;
					}
					t.Inbox.TryDequeue(out inc);
					if (inc.Peer != host || inc.Data.Length == 0) continue;
					if (inc.Data[0] == MJoinDeny)
					{
						NetworkSessionJoinError err = (NetworkSessionJoinError) (inc.Data.Length > 1 ? inc.Data[1] : 0);
						throw new NetworkSessionJoinException("The host refused to let you join (" + err + ").", err);
					}
					if (inc.Data[0] == MJoinAccept)
					{
						BinaryReader r = new BinaryReader(new MemoryStream(inc.Data, 1, inc.Data.Length - 1));
						NetworkSession s = new NetworkSession(t, host, r, locals);
						ok = true;
						SteamLink steam = t as SteamLink;
						if (steam != null) steam.EnterLobbyAsync(target.SteamLobby);
						return s;
					}
				}
				throw new NetworkSessionJoinException("Could not connect to the host.", NetworkSessionJoinError.SessionNotFound);
			}
			finally
			{
				if (!ok) t.Dispose();
			}
		}

		public static NetworkSession EndJoin(IAsyncResult result)
		{
			NetworkSessionAction action = Finish(result);
			activeSession = (NetworkSession) action.Result;
			return activeSession;
		}

		public static NetworkSession JoinInvited(
			int maxLocalGamers
		) {
			IAsyncResult result = BeginJoinInvited(maxLocalGamers, null, null);
			Wait(result);
			return EndJoinInvited(result);
		}

		public static NetworkSession JoinInvited(
			IEnumerable<SignedInGamer> localGamers
		) {
			IAsyncResult result = BeginJoinInvited(localGamers, null, null);
			Wait(result);
			return EndJoinInvited(result);
		}

		public static IAsyncResult BeginJoinInvited(
			int maxLocalGamers,
			AsyncCallback callback,
			object asyncState
		) {
			if (maxLocalGamers < 1 || maxLocalGamers > 4)
			{
				throw new ArgumentOutOfRangeException("maxLocalGamers");
			}
			return StartInvited(callback, asyncState);
		}

		public static IAsyncResult BeginJoinInvited(
			IEnumerable<SignedInGamer> localGamers,
			AsyncCallback callback,
			object asyncState
		) {
			return StartInvited(callback, asyncState);
		}

		private static IAsyncResult StartInvited(AsyncCallback callback, object asyncState)
		{
			CheckIdle();
			NetworkSessionAction action = new NetworkSessionAction(asyncState, callback, 1, null, 0, null, NetworkSessionType.PlayerMatch);
			action.Target = pendingInvite;
			pendingInvite = null;
			activeAction = action;
			action.Run(a =>
			{
				if (a.Target == null)
				{
					throw new NetworkSessionJoinException("There is no game invite to accept.", NetworkSessionJoinError.SessionNotFound);
				}
				return JoinWork(a.Target, PickLocalGamers(1, null));
			});
			return action;
		}

		private static AvailableNetworkSession pendingInvite;
		private static int gameThreadId = -1;

		/// <summary>
		/// Called every frame by GamerServicesDispatcher.Update (game thread): a Steam "Join Game" or accepted
		/// Steam invite becomes XNA's InviteAccepted event, and the game then calls JoinInvited.
		/// </summary>
		internal static void SetGameThread()
		{
			gameThreadId = Thread.CurrentThread.ManagedThreadId;
		}

		internal static void PollInvites()
		{
			if (Thread.CurrentThread.ManagedThreadId != gameThreadId || !SteamLink.Available) return;
			ulong[] target;
			byte[] info;
			if (!SteamLink.TakeInvite(out target, out info)) return;
			AvailableNetworkSession s = ParseSessionInfo(info, NetConfig.GameKey, NetworkSessionType.PlayerMatch, null, null);
			if (s == null)
			{
				NetConfig.Log("Steam invite is for a different game or version");
				return;
			}
			s.SteamHost = target[0];
			s.SteamLobby = target[1];
			pendingInvite = s;
			bool already = activeSession != null && !activeSession.IsDisposed && activeSession.Host != null &&
				activeSession.hostPeer != null && activeSession.hostPeer.SteamId == target[0];
			SignedInGamer me = Gamer.SignedInGamers.Count > 0 ? Gamer.SignedInGamers[0] : null;
			if (InviteAccepted != null)
			{
				NetConfig.Log("Steam invite to " + s.HostGamertag + "'s game: handing it to the game");
				InviteAccepted(null, new InviteAcceptedEventArgs(me, already));
			}
			else
			{
				NetConfig.Log("Steam invite to " + s.HostGamertag + "'s game, but this game does not handle invites; use Join Game instead");
			}
		}

		public static NetworkSession EndJoinInvited(IAsyncResult result)
		{
			NetworkSessionAction action = Finish(result);
			activeSession = (NetworkSession) action.Result;
			return activeSession;
		}

		#endregion
	}
}
