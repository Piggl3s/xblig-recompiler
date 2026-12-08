#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 */
#endregion

#region Using Statements
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Threading;
#endregion

namespace Microsoft.Xna.Framework.GamerServices
{
	public static class Guide
	{
		#region Public Static Properties

		public static bool IsScreenSaverEnabled
		{
			// FIXME: Should we use SDL here? -flibit
			get
			{
				return SDL2.SDL.SDL_IsScreenSaverEnabled() == SDL2.SDL.SDL_bool.SDL_TRUE;
			}
			set
			{
				if (value)
				{
					SDL2.SDL.SDL_EnableScreenSaver();
				}
				else
				{
					SDL2.SDL.SDL_DisableScreenSaver();
				}
			}
		}

		public static bool IsTrialMode
		{
			get;
			set;
		}

		public static bool IsVisible
		{
			get
			{
				return false;
			}
			set
			{
			}
		}

		public static NotificationPosition NotificationPosition
		{
			get
			{
				return position;
			}
			set
			{
				if (value != position)
				{
					position = value;
				}
			}
		}

		public static bool SimulateTrialMode
		{
			get;
			set;
		}

		#endregion

		#region Private Static Variables

		private static NotificationPosition position = NotificationPosition.BottomRight;

		#endregion

		#region Async Object Type

		internal class GuideAction : IAsyncResult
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
				get;
				private set;
			}

			public readonly AsyncCallback Callback;
			public int? MessageResult;
			public string TextResult;

			// XbligPort: complete on a worker thread and invoke the callback, like XNA does on Xbox
			internal void CompleteSoon(Action work = null)
			{
				ThreadPool.QueueUserWorkItem(_ =>
				{
					try { if (work != null) work(); else Thread.Sleep(30); } catch { }
					IsCompleted = true;
					if (Callback != null) Callback(this);
				});
			}

			public GuideAction(object state, AsyncCallback callback)
			{
				AsyncState = state;
				Callback = callback;
				IsCompleted = false;
				AsyncWaitHandle = new ManualResetEvent(true);
			}
		}

		#endregion

		#region Static Constructor

		static Guide()
		{
			IsTrialMode = false;
			SimulateTrialMode = false;
		}

		#endregion

		#region Public Static Methods

		public static IAsyncResult BeginShowKeyboardInput(
			PlayerIndex player,
			string title,
			string description,
			string defaultText,
			AsyncCallback callback,
			object state
		) {
			return BeginShowKeyboardInput(
				player,
				title,
				description,
				defaultText,
				callback,
				state,
				false
			);
		}

		public static IAsyncResult BeginShowKeyboardInput(
			PlayerIndex player,
			string title,
			string description,
			string defaultText,
			AsyncCallback callback,
			object state,
			bool usePasswordMode
		) {
			// XbligPort: no on-screen keyboard on PC yet - accept the default text
			GuideAction action = new GuideAction(state, callback) { TextResult = defaultText ?? "" };
			action.CompleteSoon();
			return action;
		}

		public static string EndShowKeyboardInput(IAsyncResult result)
		{
			GuideAction action = result as GuideAction;
			return action != null ? action.TextResult : "";
		}

		public static IAsyncResult BeginShowMessageBox(
			string title,
			string text,
			IEnumerable<string> buttons,
			int focusButton,
			MessageBoxIcon icon,
			AsyncCallback callback,
			object state
		) {
			return BeginShowMessageBox(PlayerIndex.One, title, text, buttons, focusButton, icon, callback, state);
		}

		public static IAsyncResult BeginShowMessageBox(
			PlayerIndex player,
			string title,
			string text,
			IEnumerable<string> buttons,
			int focusButton,
			MessageBoxIcon icon,
			AsyncCallback callback,
			object state
		) {
			List<string> list = buttons != null ? new List<string>(buttons) : new List<string>();
			GuideAction action = new GuideAction(state, callback);
			action.CompleteSoon(() => { action.MessageResult = WinMessageBox(title, text, list); });
			return action;
		}

		[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
		private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

		// XbligPort: show Xbox Guide message boxes as a Windows dialog (Yes/No/Cancel map to buttons 1/2/3)
		private static int? WinMessageBox(string title, string text, List<string> buttons)
		{
			string body = text ?? "";
			uint type = 0x40000; // MB_TOPMOST
			if (buttons.Count >= 2)
			{
				body += "\n\n";
				string[] keys = { "Yes", "No", "Cancel" };
				for (int i = 0; i < buttons.Count && i < 3; i++) body += keys[i] + " = " + buttons[i] + "\n";
				type |= buttons.Count >= 3 ? 0x3u : 0x4u; // MB_YESNOCANCEL : MB_YESNO
			}
			int r;
			try { r = MessageBoxW(IntPtr.Zero, body, title ?? "", type); }
			catch { return buttons.Count > 0 ? (int?)0 : null; }
			switch (r)
			{
				case 1: return 0;      // OK
				case 6: return 0;      // Yes
				case 7: return 1;      // No
				case 2: return buttons.Count >= 3 ? (int?)2 : null; // Cancel
				default: return null;
			}
		}

		public static int? EndShowMessageBox(IAsyncResult result)
		{
			GuideAction action = result as GuideAction;
			return action != null ? action.MessageResult : null;
		}

		public static void DelayNotifications(TimeSpan delay)
		{
		}

		public static void ShowComposeMessage(
			PlayerIndex player,
			string text,
			IEnumerable<Gamer> recipients
		) {
		}

		public static void ShowFriendRequest(PlayerIndex player, Gamer gamer)
		{
		}

		public static void ShowFriends(PlayerIndex player)
		{
			Microsoft.Xna.Framework.Net.SteamLink.ShowInviteDialog();
		}

		public static void ShowGameInvite(
			PlayerIndex player,
			IEnumerable<Gamer> recipients
		) {
			// XbligPort: Steam mode opens Steam's "invite friends" overlay
			Microsoft.Xna.Framework.Net.SteamLink.ShowInviteDialog();
		}

		public static void ShowGameInvite(string sessionId)
		{
			Microsoft.Xna.Framework.Net.SteamLink.ShowInviteDialog();
		}

		public static void ShowGamerCard(PlayerIndex player, Gamer gamer)
		{
		}

		public static void ShowMarketplace(PlayerIndex player)
		{
		}

		public static void ShowMessages(PlayerIndex player)
		{
		}

		public static void ShowParty(PlayerIndex player)
		{
		}

		public static void ShowPartySessions(PlayerIndex player)
		{
		}

		public static void ShowPlayerReview(PlayerIndex player, Gamer gamer)
		{
		}

		public static void ShowPlayers(PlayerIndex player)
		{
		}

		public static void ShowSignIn(int paneCount, bool onlineOnly)
		{
		}

		public static void ShowAchievementsEXT(PlayerIndex player)
		{
		}

		#endregion
	}
}
