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
using System.IO;
using System.Globalization;
#endregion

namespace Microsoft.Xna.Framework.GamerServices
{
	public sealed class GamerProfile : IDisposable
	{
		#region Public Properties

		public int GamerScore
		{
			get;
			private set;
		}

		public GamerZone GamerZone
		{
			get;
			private set;
		}

		public string Motto
		{
			get;
			private set;
		}

		public RegionInfo Region
		{
			get;
			private set;
		}

		public float Reputation
		{
			get;
			private set;
		}

		public int TitlesPlayed
		{
			get;
			private set;
		}

		public int TotalAchievements
		{
			get;
			private set;
		}

		public bool IsDisposed
		{
			get;
			private set;
		}

		#endregion

		#region Internal Constructor

		internal GamerProfile()
		{
			IsDisposed = false;

			// TODO: Everything below
			GamerScore = 0;
			GamerZone = GamerZone.Pro; // WUBWUBWUBWUBWUB
			Motto = string.Empty;
			Region = RegionInfo.CurrentRegion;
			Reputation = 5.0f;
			TitlesPlayed = 1;
			TotalAchievements = 0;
		}

		#endregion

		#region Public Methods

		public void Dispose()
		{
			IsDisposed = true;
		}

		// XbligPort: games load this with Texture2D.FromStream, which throws on null.
		// Return a plain 64x64 placeholder gamer picture instead.
		static readonly byte[] placeholderPicture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAAu0lEQVR42u3Yyw2EMAxF0VcORVDJVMxmNlTENAAKY4M/uZILuEdCJI6W9VN6BAAAAAAAAAAAAOC52b57PcAv+myyAy7SH2Lo/Xpfg0LqHQ2KqvcyADDUuxgAAAgGGOvtBj4hAAA4iTsAyt9GO+wDHTayDjtxk1cJHrYAAADAb3Syk7jwbbT2Uu9SbzQoQ73FoAzpFoZS1f9hmAzwQv1dgxLW3zIoZ/24YQ5ASP2gAUB+QGD9iAEAAADFAQeg+hjfh+yylgAAAABJRU5ErkJggg==");

		public Stream GetGamerPicture()
		{
			return new MemoryStream(placeholderPicture, false);
		}

		#endregion
	}
}
