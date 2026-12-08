#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 */
#endregion

#region Using Statements
using System.Collections.Generic;
#endregion

namespace Microsoft.Xna.Framework.GamerServices
{
	public sealed class SignedInGamerCollection : GamerCollection<SignedInGamer>
	{
		#region Public Properties

		public SignedInGamer this[PlayerIndex index]
		{
			get
			{
				int id = (int) index;
				if (id >= collection.Count)
				{
					return null;
				}
				/* XbligPort: players 2-4 only count as signed in while their
				 * controller is plugged in. Games check that every signed-in
				 * player has a connected controller and pause otherwise.
				 */
				if (index != PlayerIndex.One && !Microsoft.Xna.Framework.Input.GamePad.GetState(index).IsConnected)
				{
					return null;
				}
				return collection[id];
			}
		}

		#endregion

		#region Internal Constructor

		internal SignedInGamerCollection(List<SignedInGamer> collection) : base(collection)
		{
		}

		#endregion
	}
}
