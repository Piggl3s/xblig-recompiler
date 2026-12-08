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
#endregion

namespace Microsoft.Xna.Framework.GamerServices
{
	public static class GamerServicesDispatcher
	{
		#region Public Static Properties

		public static bool IsInitialized
		{
			get;
			private set;
		}

		public static IntPtr WindowHandle
		{
			get;
			set;
		}

		#endregion

		#region Public Static Events

#pragma warning disable 0067
		// This should never happen, but lol XNA4 compliance -flibit
		public static event EventHandler<EventArgs> InstallingTitleUpdate;
#pragma warning restore 0067

		#endregion

		#region Public Static Methods

		// XbligPort: kept so stand-in avatars can find the GraphicsDevice
		private static IServiceProvider services;

		internal static Microsoft.Xna.Framework.Graphics.GraphicsDevice GraphicsDevice
		{
			get
			{
				if (services == null) return null;
				Microsoft.Xna.Framework.Graphics.IGraphicsDeviceService gds =
					services.GetService(typeof(Microsoft.Xna.Framework.Graphics.IGraphicsDeviceService)) as Microsoft.Xna.Framework.Graphics.IGraphicsDeviceService;
				return gds == null ? null : gds.GraphicsDevice;
			}
		}

		public static void Initialize(IServiceProvider serviceProvider)
		{
			services = serviceProvider;
			IsInitialized = true;

			AppDomain.CurrentDomain.ProcessExit += (o, e) =>
			{
				IsInitialized = false;
			};

			List<SignedInGamer> startGamers = new List<SignedInGamer>(1);
			Microsoft.Xna.Framework.Net.NetworkSession.SetGameThread();

			// XbligPort: player one is named after [Network] PlayerName in xblig.ini (default: the Windows user name)
			string name = Microsoft.Xna.Framework.Net.NetConfig.PlayerName;
			if (Microsoft.Xna.Framework.Net.SteamLink.EnsureInit() &&
				Microsoft.Xna.Framework.Net.NetConfig.Get("PlayerName", "").Length == 0 &&
				!string.IsNullOrEmpty(Microsoft.Xna.Framework.Net.SteamLink.PersonaName))
			{
				// Steam mode: other players see your Steam name
				name = Microsoft.Xna.Framework.Net.SteamLink.PersonaName;
			}
			startGamers.Add(new SignedInGamer(
				name,
				IsInitialized
			));

			// FIXME: This is stupid -flibit
			startGamers.Add(new SignedInGamer(
				name + " (2)",
				IsInitialized,
				true,
				PlayerIndex.Two
			));
			startGamers.Add(new SignedInGamer(
				name + " (3)",
				IsInitialized,
				true,
				PlayerIndex.Three
			));
			startGamers.Add(new SignedInGamer(
				name + " (4)",
				IsInitialized,
				true,
				PlayerIndex.Four
			));

			Gamer.SignedInGamers = new SignedInGamerCollection(startGamers);
			foreach (SignedInGamer gamer in Gamer.SignedInGamers)
			{
				SignedInGamer.OnSignIn(gamer);
			}
		}

		public static void Update()
		{
			// XbligPort: Steam "Join Game" / invites become XNA's NetworkSession.InviteAccepted
			Microsoft.Xna.Framework.Net.NetworkSession.PollInvites();
		}

		internal static bool UpdateAsync()
		{
			// If a thread's calling this after we quit, tell it to panic!
			if (IsInitialized)
			{
				Update();
			}
			return IsInitialized;
		}

		#endregion
	}
}
