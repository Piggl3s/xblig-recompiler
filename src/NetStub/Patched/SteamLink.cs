#region License
/* XbligPort networking for FNA.NetStub - Steam mode.
 * Uses the Steamworks flat API (steam_api64.dll from the Steamworks SDK) directly:
 * lobbies to advertise and find games, Steam friends' "Join Game" / invites, and
 * ISteamNetworkingMessages (Steam's relay network) to carry the game's traffic.
 * Released under the Microsoft Public License, like FNA.NetStub.
 */
#endregion

#region Using Statements
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

using Microsoft.Xna.Framework.GamerServices;
#endregion

namespace Microsoft.Xna.Framework.Net
{
	internal static class SteamNative
	{
		private const string Lib = "steam_api64";
		private const CallingConvention CC = CallingConvention.Cdecl;

		[DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
		public static extern IntPtr LoadLibrary(string path);

		[DllImport(Lib, CallingConvention = CC)] public static extern int SteamAPI_InitFlat(byte[] errMsg);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_Shutdown();
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_IsSteamRunning();
		[DllImport(Lib, CallingConvention = CC)] public static extern int SteamAPI_GetHSteamPipe();
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ManualDispatch_Init();
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ManualDispatch_RunFrame(int pipe);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ManualDispatch_GetNextCallback(int pipe, IntPtr callbackMsg);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ManualDispatch_FreeLastCallback(int pipe);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ManualDispatch_GetAPICallResult(int pipe, ulong call, IntPtr result, int size, int expected, [MarshalAs(UnmanagedType.I1)] out bool failed);

		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_SteamMatchmaking_v009();
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_SteamFriends_v018();
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_SteamUser_v023();
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_SteamNetworkingUtils_SteamAPI_v004();

		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamUser_GetSteamID(IntPtr self);
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_ISteamFriends_GetPersonaName(IntPtr self);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ISteamFriends_SetRichPresence(IntPtr self, byte[] key, byte[] value);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamFriends_ClearRichPresence(IntPtr self);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(IntPtr self, ulong lobby);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(IntPtr self);

		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamMatchmaking_CreateLobby(IntPtr self, int lobbyType, int maxMembers);
		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamMatchmaking_JoinLobby(IntPtr self, ulong lobby);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamMatchmaking_LeaveLobby(IntPtr self, ulong lobby);
		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamMatchmaking_RequestLobbyList(IntPtr self);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamMatchmaking_AddRequestLobbyListStringFilter(IntPtr self, byte[] key, byte[] value, int comparison);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter(IntPtr self, int filter);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_ISteamMatchmaking_AddRequestLobbyListResultCountFilter(IntPtr self, int max);
		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamMatchmaking_GetLobbyByIndex(IntPtr self, int index);
		[DllImport(Lib, CallingConvention = CC)] public static extern IntPtr SteamAPI_ISteamMatchmaking_GetLobbyData(IntPtr self, ulong lobby, byte[] key);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ISteamMatchmaking_SetLobbyData(IntPtr self, ulong lobby, byte[] key, byte[] value);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ISteamMatchmaking_SetLobbyJoinable(IntPtr self, ulong lobby, [MarshalAs(UnmanagedType.I1)] bool joinable);
		[DllImport(Lib, CallingConvention = CC)] public static extern ulong SteamAPI_ISteamMatchmaking_GetLobbyOwner(IntPtr self, ulong lobby);

		[DllImport(Lib, CallingConvention = CC)] public static extern int SteamAPI_ISteamNetworkingMessages_SendMessageToUser(IntPtr self, byte[] identity, byte[] data, uint size, int flags, int channel);
		[DllImport(Lib, CallingConvention = CC)] public static extern int SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(IntPtr self, int channel, IntPtr[] messages, int max);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(IntPtr self, byte[] identity);
		[DllImport(Lib, CallingConvention = CC)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(IntPtr self, byte[] identity);
		[DllImport(Lib, CallingConvention = CC)] public static extern void SteamAPI_SteamNetworkingMessage_t_Release(IntPtr message);

		public static byte[] Utf8(string s)
		{
			byte[] b = Encoding.UTF8.GetBytes(s ?? "");
			byte[] z = new byte[b.Length + 1];
			Buffer.BlockCopy(b, 0, z, 0, b.Length);
			return z;
		}

		public static string FromUtf8(IntPtr p)
		{
			if (p == IntPtr.Zero) return "";
			int n = 0;
			while (Marshal.ReadByte(p, n) != 0) n += 1;
			byte[] b = new byte[n];
			Marshal.Copy(p, b, 0, n);
			return Encoding.UTF8.GetString(b);
		}

		/// <summary>A SteamNetworkingIdentity holding a Steam ID (136 bytes).</summary>
		public static byte[] Identity(ulong steamId)
		{
			byte[] id = new byte[136];
			NetTransport.WriteUInt(id, 0, 16);   // k_ESteamNetworkingIdentityType_SteamID
			NetTransport.WriteUInt(id, 4, 8);
			NetTransport.WriteUInt(id, 8, (uint) steamId);
			NetTransport.WriteUInt(id, 12, (uint) (steamId >> 32));
			return id;
		}

		public static ulong IdentitySteamId(IntPtr identity)
		{
			if (Marshal.ReadInt32(identity, 0) != 16) return 0;
			return (ulong) Marshal.ReadInt64(identity, 8);
		}
	}

	/// <summary>Steam mode connection: lobbies for finding games, Steam's relay network for traffic.</summary>
	internal sealed class SteamLink : NetLink
	{
		#region Steam setup (once per process)

		private const int CbSteamAPICallCompleted = 703, CbLobbyCreated = 513, CbLobbyEnter = 504, CbLobbyMatchList = 510,
			CbGameLobbyJoinRequested = 333, CbSessionRequest = 1251, CbSessionFailed = 1252;

		private const int SendReliable_ = 8, SendNoNagle = 1;
		private const int MaxChunk = 256 * 1024;

		private static readonly object initGate = new object();
		private static bool initTried, available;
		private static int pipe;
		private static IntPtr matchmaking, messages, friends, user;
		private static Thread pump;
		private static readonly Dictionary<ulong, CallWaiter> waiters = new Dictionary<ulong, CallWaiter>();
		private static volatile SteamLink current;

		public static ulong MySteamId { get; private set; }
		public static string PersonaName { get; private set; }

		private sealed class CallWaiter
		{
			public readonly ManualResetEvent Done = new ManualResetEvent(false);
			public int CallbackId;
			public int Size;
			public byte[] Result;
		}

		/// <summary>Start Steam if Mode=Steam (safe to call often). Returns false when Steam can't be used.</summary>
		public static bool EnsureInit()
		{
			lock (initGate)
			{
				if (initTried) return available;
				initTried = true;
				if (!NetConfig.UseSteam) return false;
				try
				{
					string dir = AppDomain.CurrentDomain.BaseDirectory;
					// the converter copies the 64-bit or 32-bit Steam library (both named steam_api64.dll) to match the game
					string dll = Path.Combine(dir, "steam_api64.dll");
					if (!File.Exists(dll))
					{
						NetConfig.Log("Steam mode: " + dll + " is missing; using normal network play.");
						return false;
					}
					SteamNative.LoadLibrary(dll);
					string appId = NetConfig.SteamAppId.ToString();
					Environment.SetEnvironmentVariable("SteamAppId", appId);
					Environment.SetEnvironmentVariable("SteamGameId", appId);
					byte[] err = new byte[1024];
					int result = SteamNative.SteamAPI_InitFlat(err);
					if (result != 0)
					{
						NetConfig.Log("Steam mode: Steam did not start (" + result + ": " + Encoding.UTF8.GetString(err).TrimEnd('\0') + "). Is Steam running? Using normal network play.");
						return false;
					}
					SteamNative.SteamAPI_ManualDispatch_Init();
					pipe = SteamNative.SteamAPI_GetHSteamPipe();
					matchmaking = SteamNative.SteamAPI_SteamMatchmaking_v009();
					messages = SteamNative.SteamAPI_SteamNetworkingMessages_SteamAPI_v002();
					friends = SteamNative.SteamAPI_SteamFriends_v018();
					user = SteamNative.SteamAPI_SteamUser_v023();
					MySteamId = SteamNative.SteamAPI_ISteamUser_GetSteamID(user);
					PersonaName = SteamNative.FromUtf8(SteamNative.SteamAPI_ISteamFriends_GetPersonaName(friends));
					IntPtr utils = SteamNative.SteamAPI_SteamNetworkingUtils_SteamAPI_v004();
					if (utils != IntPtr.Zero) SteamNative.SteamAPI_ISteamNetworkingUtils_InitRelayNetworkAccess(utils);
					available = true;

					pump = new Thread(PumpLoop);
					pump.IsBackground = true;
					pump.Name = "XbligPort Steam";
					pump.Start();
					AppDomain.CurrentDomain.ProcessExit += (o, e) =>
					{
						try { SteamNative.SteamAPI_Shutdown(); } catch { }
					};
					NetConfig.Log("Steam mode ready: signed in as " + PersonaName + " (app " + appId + ")");
					SetPresence("status", "Playing " + NetConfig.GameKey);
					return true;
				}
				catch (Exception e)
				{
					NetConfig.Log("Steam mode failed to start: " + e.Message + " - using normal network play.");
					available = false;
					return false;
				}
			}
		}

		public static bool Available
		{
			get { return available; }
		}

		private static void SetPresence(string key, string value)
		{
			try
			{
				SteamNative.SteamAPI_ISteamFriends_SetRichPresence(friends, SteamNative.Utf8(key), SteamNative.Utf8(value));
			}
			catch
			{
			}
		}

		private static void PumpLoop()
		{
			int msgSize = IntPtr.Size == 8 ? 24 : 16;
			IntPtr msg = Marshal.AllocHGlobal(msgSize);
			IntPtr[] incoming = new IntPtr[64];
			while (true)
			{
				try
				{
					SteamNative.SteamAPI_ManualDispatch_RunFrame(pipe);
					while (SteamNative.SteamAPI_ManualDispatch_GetNextCallback(pipe, msg))
					{
						try
						{
							int id = Marshal.ReadInt32(msg, 4);
							IntPtr param = Marshal.ReadIntPtr(msg, 8);
							int size = Marshal.ReadInt32(msg, IntPtr.Size == 8 ? 16 : 12);
							HandleCallback(id, param, size);
						}
						finally
						{
							SteamNative.SteamAPI_ManualDispatch_FreeLastCallback(pipe);
						}
					}

					SteamLink link = current;
					int n;
					while ((n = SteamNative.SteamAPI_ISteamNetworkingMessages_ReceiveMessagesOnChannel(messages, 0, incoming, incoming.Length)) > 0)
					{
						for (int i = 0; i < n; i += 1)
						{
							try
							{
								IntPtr m = incoming[i];
								IntPtr data = Marshal.ReadIntPtr(m, 0);
								int len = Marshal.ReadInt32(m, IntPtr.Size);
								ulong from = SteamNative.IdentitySteamId(new IntPtr(m.ToInt64() + (IntPtr.Size == 8 ? 16 : 12)));
								byte[] bytes = new byte[len];
								if (len > 0) Marshal.Copy(data, bytes, 0, len);
								if (link != null && from != 0) link.Receive(from, bytes);
							}
							finally
							{
								SteamNative.SteamAPI_SteamNetworkingMessage_t_Release(incoming[i]);
							}
						}
						if (n < incoming.Length) break;
					}
				}
				catch (Exception e)
				{
					NetConfig.Log("Steam pump: " + e.Message);
				}
				Thread.Sleep(5);
			}
		}

		private static void HandleCallback(int id, IntPtr param, int size)
		{
			switch (id)
			{
				case CbSteamAPICallCompleted:
				{
					ulong call = (ulong) Marshal.ReadInt64(param, 0);
					CallWaiter w;
					lock (waiters)
					{
						if (!waiters.TryGetValue(call, out w)) return;
						waiters.Remove(call);
					}
					IntPtr buf = Marshal.AllocHGlobal(w.Size);
					try
					{
						bool failed;
						if (SteamNative.SteamAPI_ManualDispatch_GetAPICallResult(pipe, call, buf, w.Size, w.CallbackId, out failed) && !failed)
						{
							w.Result = new byte[w.Size];
							Marshal.Copy(buf, w.Result, 0, w.Size);
						}
					}
					finally
					{
						Marshal.FreeHGlobal(buf);
					}
					w.Done.Set();
					break;
				}
				case CbSessionRequest:
				{
					ulong from = SteamNative.IdentitySteamId(param);
					SteamLink link = current;
					if (link != null && (link.AcceptNewPeers || link.Knows(from)))
					{
						SteamNative.SteamAPI_ISteamNetworkingMessages_AcceptSessionWithUser(messages, SteamNative.Identity(from));
					}
					break;
				}
				case CbSessionFailed:
				{
					ulong from = SteamNative.IdentitySteamId(param);
					SteamLink link = current;
					if (link != null && from != 0) link.Lost(from);
					break;
				}
				case CbGameLobbyJoinRequested:
				{
					// a friend's "Join Game", or an accepted Steam invite, while this game is running
					ulong lobby = (ulong) Marshal.ReadInt64(param, 0);
					ThreadPool.QueueUserWorkItem(_ => PrepareInvite(lobby));
					break;
				}
			}
		}

		/// <summary>Run an async Steam call and wait for its result struct.</summary>
		private static byte[] Await(ulong call, int callbackId, int size, int timeoutMs)
		{
			if (call == 0) return null;
			CallWaiter w = new CallWaiter { CallbackId = callbackId, Size = size };
			lock (waiters) waiters[call] = w;
			if (!w.Done.WaitOne(timeoutMs))
			{
				lock (waiters) waiters.Remove(call);
				return null;
			}
			return w.Result;
		}

		private static ulong ReadU64(byte[] b, int o)
		{
			return BitConverter.ToUInt64(b, o);
		}

		#endregion

		#region Finding, invites

		private const string KeyGame = "xblig_game", KeyInfo = "xblig_info", KeyHost = "xblig_host";

		/// <summary>Public lobbies of this game: (host Steam ID, lobby ID, session info bytes).</summary>
		public static List<KeyValuePair<ulong[], byte[]>> FindLobbies(string gameKey)
		{
			List<KeyValuePair<ulong[], byte[]>> found = new List<KeyValuePair<ulong[], byte[]>>();
			if (!EnsureInit()) return found;
			SteamNative.SteamAPI_ISteamMatchmaking_AddRequestLobbyListStringFilter(matchmaking, SteamNative.Utf8(KeyGame), SteamNative.Utf8(LobbyGameValue(gameKey)), 0);
			SteamNative.SteamAPI_ISteamMatchmaking_AddRequestLobbyListDistanceFilter(matchmaking, 3);
			SteamNative.SteamAPI_ISteamMatchmaking_AddRequestLobbyListResultCountFilter(matchmaking, 50);
			byte[] r = Await(SteamNative.SteamAPI_ISteamMatchmaking_RequestLobbyList(matchmaking), CbLobbyMatchList, 4, 8000);
			if (r == null)
			{
				NetConfig.Log("Steam lobby search got no answer");
				return found;
			}
			int count = (int) BitConverter.ToUInt32(r, 0);
			for (int i = 0; i < count; i += 1)
			{
				ulong lobby = SteamNative.SteamAPI_ISteamMatchmaking_GetLobbyByIndex(matchmaking, i);
				byte[] info = LobbyInfo(lobby);
				ulong host;
				ulong.TryParse(LobbyData(lobby, KeyHost), out host);
				if (info != null && host != 0 && host != MySteamId) found.Add(new KeyValuePair<ulong[], byte[]>(new ulong[] { host, lobby }, info));
			}
			return found;
		}

		private static string LobbyGameValue(string gameKey)
		{
			return gameKey + "/" + NetConfig.ProtocolVersion;
		}

		private static string LobbyData(ulong lobby, string key)
		{
			return SteamNative.FromUtf8(SteamNative.SteamAPI_ISteamMatchmaking_GetLobbyData(matchmaking, lobby, SteamNative.Utf8(key)));
		}

		private static byte[] LobbyInfo(ulong lobby)
		{
			try
			{
				string b64 = LobbyData(lobby, KeyInfo);
				return b64.Length == 0 ? null : Convert.FromBase64String(b64);
			}
			catch
			{
				return null;
			}
		}

		private static readonly object inviteGate = new object();
		private static ulong[] pendingInvite;   // host, lobby
		private static byte[] pendingInviteInfo;
		private static bool inviteReady;

		private static void PrepareInvite(ulong lobby)
		{
			try
			{
				NetConfig.Log("Steam: asked to join lobby " + lobby);
				byte[] r = Await(SteamNative.SteamAPI_ISteamMatchmaking_JoinLobby(matchmaking, lobby), CbLobbyEnter, 24, 10000);
				if (r == null)
				{
					NetConfig.Log("Steam: could not enter that lobby");
					return;
				}
				ulong host;
				ulong.TryParse(LobbyData(lobby, KeyHost), out host);
				if (host == 0) host = SteamNative.SteamAPI_ISteamMatchmaking_GetLobbyOwner(matchmaking, lobby);
				byte[] info = LobbyInfo(lobby);
				SteamNative.SteamAPI_ISteamMatchmaking_LeaveLobby(matchmaking, lobby);
				if (host == 0 || host == MySteamId || info == null)
				{
					NetConfig.Log("Steam: that lobby is not a joinable game");
					return;
				}
				lock (inviteGate)
				{
					pendingInvite = new ulong[] { host, lobby };
					pendingInviteInfo = info;
					inviteReady = true;
				}
			}
			catch (Exception e)
			{
				NetConfig.Log("Steam invite: " + e.Message);
			}
		}

		/// <summary>A Steam join request that is ready to be handed to the game (game thread).</summary>
		public static bool TakeInvite(out ulong[] target, out byte[] info)
		{
			lock (inviteGate)
			{
				target = pendingInvite;
				info = pendingInviteInfo;
				if (!inviteReady) return false;
				inviteReady = false;
				return true;
			}
		}

		/// <summary>Guide.ShowGameInvite: open Steam's invite dialog for the current game.</summary>
		public static void ShowInviteDialog()
		{
			SteamLink link = current;
			if (!available || link == null || link.lobby == 0)
			{
				return;
			}
			SteamNative.SteamAPI_ISteamFriends_ActivateGameOverlayInviteDialog(friends, link.lobby);
		}

		#endregion

		#region Connection

		private readonly Dictionary<ulong, NetPeer> peers = new Dictionary<ulong, NetPeer>();
		private readonly Dictionary<ulong, MemoryStream> assembling = new Dictionary<ulong, MemoryStream>();
		private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
		private ulong lobby;
		private string lastPublished;

		private SteamLink()
		{
			current = this;
		}

		public static SteamLink CreateClient()
		{
			if (!EnsureInit()) throw new NetworkException("Steam is not available.");
			return new SteamLink();
		}

		public static SteamLink CreateHost(int maxGamers)
		{
			if (!EnsureInit()) throw new NetworkException("Steam is not available.");
			SteamLink link = new SteamLink();
			link.AcceptNewPeers = true;
			byte[] r = Await(SteamNative.SteamAPI_ISteamMatchmaking_CreateLobby(matchmaking, 2 /* public */, Math.Max(2, Math.Min(250, maxGamers))), CbLobbyCreated, 16, 10000);
			if (r == null || BitConverter.ToInt32(r, 0) != 1)
			{
				link.Dispose();
				throw new NetworkException("Steam could not create a lobby.");
			}
			link.lobby = ReadU64(r, 8);
			SteamNative.SteamAPI_ISteamMatchmaking_SetLobbyData(matchmaking, link.lobby, SteamNative.Utf8(KeyGame), SteamNative.Utf8(LobbyGameValue(NetConfig.GameKey)));
			SteamNative.SteamAPI_ISteamMatchmaking_SetLobbyData(matchmaking, link.lobby, SteamNative.Utf8(KeyHost), SteamNative.Utf8(MySteamId.ToString()));
			SetPresence("connect", "+connect_lobby " + link.lobby);
			NetConfig.Log("Steam: hosting in lobby " + link.lobby);
			return link;
		}

		public NetPeer Connect(ulong steamId)
		{
			NetPeer p = new NetPeer();
			p.SteamId = steamId;
			p.LastHeard = Now;
			lock (peers) peers[steamId] = p;
			return p;
		}

		/// <summary>Join the host's lobby too, so friends see "Join Game" on everyone in the game.</summary>
		public void EnterLobbyAsync(ulong lobbyId)
		{
			if (lobbyId == 0) return;
			lobby = lobbyId;
			ThreadPool.QueueUserWorkItem(_ =>
			{
				try
				{
					Await(SteamNative.SteamAPI_ISteamMatchmaking_JoinLobby(matchmaking, lobbyId), CbLobbyEnter, 24, 10000);
					SetPresence("connect", "+connect_lobby " + lobbyId);
				}
				catch
				{
				}
			});
		}

		private bool Knows(ulong steamId)
		{
			lock (peers) return peers.ContainsKey(steamId);
		}

		private void Lost(ulong steamId)
		{
			NetPeer p;
			lock (peers)
			{
				if (!peers.TryGetValue(steamId, out p)) return;
				peers.Remove(steamId);
			}
			if (!p.Dead)
			{
				p.Dead = true;
				NetConfig.Log("Steam: lost connection to " + steamId);
				DeadPeers.Enqueue(p);
			}
		}

		// pump thread
		private void Receive(ulong from, byte[] bytes)
		{
			NetPeer p;
			lock (peers)
			{
				if (!peers.TryGetValue(from, out p))
				{
					if (!AcceptNewPeers) return;
					p = new NetPeer();
					p.SteamId = from;
					peers[from] = p;
				}
			}
			p.LastHeard = Now;
			p.BytesReceived += bytes.Length;
			if (bytes.Length == 0) return;
			byte kind = bytes[0];
			if (kind == 3)
			{
				Lost(from);
				return;
			}
			if (kind == 2)
			{
				byte[] body = new byte[bytes.Length - 1];
				Buffer.BlockCopy(bytes, 1, body, 0, body.Length);
				Inbox.Enqueue(new NetIncoming { Peer = p, Data = body });
				return;
			}
			// reliable chunks: 0 = last (or only) chunk, 1 = more follow
			MemoryStream ms;
			if (!assembling.TryGetValue(from, out ms))
			{
				ms = new MemoryStream();
				assembling[from] = ms;
			}
			ms.Write(bytes, 1, bytes.Length - 1);
			if (kind == 0)
			{
				Inbox.Enqueue(new NetIncoming { Peer = p, Data = ms.ToArray() });
				ms.SetLength(0);
			}
		}

		private void Send(NetPeer p, byte kind, byte[] data, int offset, int count, int flags)
		{
			byte[] packet = new byte[count + 1];
			packet[0] = kind;
			Buffer.BlockCopy(data, offset, packet, 1, count);
			int result = SteamNative.SteamAPI_ISteamNetworkingMessages_SendMessageToUser(messages, SteamNative.Identity(p.SteamId), packet, (uint) packet.Length, flags, 0);
			p.BytesSent += packet.Length;
			p.LastSend = Now;
			if (result != 1 && result != 0)
			{
				NetConfig.Log("Steam: send to " + p.SteamId + " failed (" + result + ")");
			}
		}

		public override long Now
		{
			get { return clock.ElapsedMilliseconds; }
		}

		public override List<NetPeer> Peers
		{
			get
			{
				lock (peers) return new List<NetPeer>(peers.Values);
			}
		}

		public override void SendReliable(NetPeer p, byte[] msg)
		{
			if (p.Dead) return;
			lock (p)
			{
				int off = 0;
				do
				{
					int n = Math.Min(MaxChunk, msg.Length - off);
					bool last = off + n >= msg.Length;
					Send(p, (byte) (last ? 0 : 1), msg, off, n, SendReliable_ | SendNoNagle);
					off += n;
				} while (off < msg.Length);
			}
		}

		public override void SendUnreliable(NetPeer p, byte[] msg, bool inOrder)
		{
			if (p.Dead) return;
			if (msg.Length > 1100)
			{
				SendReliable(p, msg);
				return;
			}
			lock (p) Send(p, 2, msg, 0, msg.Length, SendNoNagle);
		}

		public override void Disconnect(NetPeer p, bool notify)
		{
			if (notify && !p.Dead)
			{
				try
				{
					Send(p, 3, new byte[0], 0, 0, SendReliable_ | SendNoNagle);
				}
				catch
				{
				}
			}
			p.Dead = true;
			lock (peers) peers.Remove(p.SteamId);
			ThreadPool.QueueUserWorkItem(_ =>
			{
				Thread.Sleep(500);
				try
				{
					SteamNative.SteamAPI_ISteamNetworkingMessages_CloseSessionWithUser(messages, SteamNative.Identity(p.SteamId));
				}
				catch
				{
				}
			});
		}

		public override bool IsFlushed(NetPeer p)
		{
			return Now - p.LastSend > 200;
		}

		public override string Describe(NetPeer p)
		{
			return "Steam user " + p.SteamId;
		}

		public override void Publish(byte[] sessionInfo)
		{
			if (lobby == 0 || !AcceptNewPeers) return;
			string text = sessionInfo == null ? "" : Convert.ToBase64String(sessionInfo);
			if (text == lastPublished) return;
			lastPublished = text;
			SteamNative.SteamAPI_ISteamMatchmaking_SetLobbyData(matchmaking, lobby, SteamNative.Utf8(KeyInfo), SteamNative.Utf8(text));
			SteamNative.SteamAPI_ISteamMatchmaking_SetLobbyJoinable(matchmaking, lobby, sessionInfo != null);
		}

		public override void Dispose()
		{
			if (lobby != 0)
			{
				try
				{
					SteamNative.SteamAPI_ISteamMatchmaking_LeaveLobby(matchmaking, lobby);
				}
				catch
				{
				}
				lobby = 0;
			}
			SetPresence("connect", "");
			if (current == this) current = null;
		}

		#endregion
	}
}
