#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 */
#endregion

#region Using Statements
using System;
using System.Collections.Generic;

using Microsoft.Xna.Framework.GamerServices;
#endregion

namespace Microsoft.Xna.Framework.Net
{
	public class NetworkGamer : Gamer
	{
		#region Public Properties

		public bool HasLeftSession
		{
			get;
			internal set;
		}

		public bool HasVoice
		{
			get;
			private set;
		}

		public byte Id
		{
			get;
			internal set;
		}

		public bool IsGuest
		{
			get;
			internal set;
		}

		public bool IsHost
		{
			get
			{
				return Session != null && Session.Host == this;
			}
		}

		public bool IsLocal
		{
			get
			{
				return (this is LocalNetworkGamer);
			}
		}

		public bool IsMutedByLocalUser
		{
			get;
			private set;
		}

		public bool IsPrivateSlot
		{
			get;
			internal set;
		}

		private bool isReady;
		public bool IsReady
		{
			get
			{
				return isReady;
			}
			set
			{
				if (!IsLocal)
				{
					throw new InvalidOperationException("IsReady can only be set on local gamers.");
				}
				if (isReady == value)
				{
					return;
				}
				isReady = value;
				if (Session != null)
				{
					Session.OnLocalReadyChanged(this);
				}
			}
		}

		internal void SetReadyFromNetwork(bool value)
		{
			isReady = value;
		}

		public bool IsTalking
		{
			get;
			private set;
		}

		public NetworkMachine Machine
		{
			get;
			set;
		}

		public TimeSpan RoundtripTime
		{
			get
			{
				if (IsLocal || Session == null)
				{
					return TimeSpan.Zero;
				}
				return Session.RoundtripTo(this);
			}
		}

		public NetworkSession Session
		{
			get;
			private set;
		}

		#endregion

		#region Internal Constructor

		internal NetworkGamer(
			NetworkSession session,
			string gamertag,
			byte id,
			NetworkMachine machine
		) : base(
			gamertag,
			gamertag
		) {
			Session = session;
			Id = id;
			Machine = machine;
			if (machine != null)
			{
				machine.Gamers.collection.Add(this);
			}

			HasLeftSession = false;
			HasVoice = false;
			IsGuest = false;
			IsMutedByLocalUser = false;
			IsPrivateSlot = false;
			IsTalking = false;
		}

		#endregion
	}

	public sealed class NetworkMachine
	{
		#region Public Properties

		public GamerCollection<NetworkGamer> Gamers
		{
			get;
			private set;
		}

		#endregion

		#region Internal Variables

		internal byte MachineId;
		internal NetworkSession Session;
		internal NetPeer Peer; // null for this PC; on clients, gamers of other PCs are reached through the host

		#endregion

		#region Internal Constructor

		internal NetworkMachine(NetworkSession session, byte machineId)
		{
			Session = session;
			MachineId = machineId;
			Gamers = new GamerCollection<NetworkGamer>(new List<NetworkGamer>());
		}

		#endregion

		#region Public Methods

		public void RemoveFromSession()
		{
			if (Session == null || Session.IsDisposed)
			{
				throw new ObjectDisposedException("NetworkMachine");
			}
			Session.RemoveMachine(this);
		}

		#endregion
	}

	public sealed class AvailableNetworkSession
	{
		#region Public Properties

		public int CurrentGamerCount
		{
			get;
			private set;
		}

		public string HostGamertag
		{
			get;
			private set;
		}

		public int OpenPrivateGamerSlots
		{
			get;
			private set;
		}

		public int OpenPublicGamerSlots
		{
			get;
			private set;
		}

		public QualityOfService QualityOfService
		{
			get;
			private set;
		}

		public NetworkSessionProperties SessionProperties
		{
			get;
			private set;
		}

		#endregion

		#region Internal Variables

		internal System.Net.IPEndPoint EndPoint;   // LAN / JoinAddress games
		internal ulong SteamHost, SteamLobby;     // Steam games
		internal NetworkSessionType SessionType;
		internal int MaxGamers;

		#endregion

		#region Internal Constructor

		internal AvailableNetworkSession(
			int numGamers,
			string host,
			int privateSlots,
			int publicSlots,
			NetworkSessionProperties properties,
			QualityOfService qos
		) {
			CurrentGamerCount = numGamers;
			HostGamertag = host;
			OpenPrivateGamerSlots = privateSlots;
			OpenPublicGamerSlots = publicSlots;
			SessionProperties = properties;
			QualityOfService = qos;
		}

		#endregion
	}
}
