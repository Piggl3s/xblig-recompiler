#region License
/* FNA.NetStub - XNA4 Xbox Live Stub DLL
 * Copyright 2019 Ethan "flibitijibibo" Lee
 *
 * Released under the Microsoft Public License.
 * See LICENSE for details.
 *
 * XbligPort: Xbox Avatars cannot be drawn on PC, so Draw shows a simple blocky stand-in figure
 * (coloured per player) wherever the game would have drawn the avatar.
 */
#endregion

#region Using Statements
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

using Microsoft.Xna.Framework.Graphics;
#endregion

namespace Microsoft.Xna.Framework.GamerServices
{
	public class AvatarRenderer : IDisposable
	{
		#region Public Constants

		public const int BoneCount = 71;

		#endregion

		#region Public Properties

		public Matrix World
		{
			get;
			set;
		}

		public Matrix View
		{
			get;
			set;
		}

		public Matrix Projection
		{
			get;
			set;
		}

		public ReadOnlyCollection<int> ParentBones
		{
			get;
			private set;
		}

		public ReadOnlyCollection<Matrix> BindPose
		{
			get
			{
				throw new InvalidOperationException("BindPose is not accessible until AvatarRenderer.State value is AvatarRendererState.Ready.");
			}
		}

		public AvatarRendererState State
		{
			get;
			private set;
		}

		public Vector3 LightColor
		{
			get;
			set;
		}

		public Vector3 LightDirection
		{
			get;
			set;
		}

		public Vector3 AmbientLightColor
		{
			get;
			set;
		}

		public bool IsDisposed
		{
			get;
			private set;
		}

		#endregion

		#region Private Variables

		private readonly Color bodyColor;
		private VertexPositionColor[] figure;
		private static BasicEffect effect;
		private static GraphicsDevice effectDevice;

		#endregion

		#region Public Constructors

		public AvatarRenderer(
			AvatarDescription avatarDescription
		) : this(avatarDescription, false) {
		}

		public AvatarRenderer(
			AvatarDescription avatarDescription,
			bool useLoadingEffect
		) {
			World = Matrix.Identity;
			View = Matrix.Identity;
			Projection = Matrix.Identity;
			ParentBones = new ReadOnlyCollection<int>(new int[]
			{
				-1, 0, 0, 0, 0, 1, 2, 2,
				3, 3, 1, 6, 5, 6, 5, 8,
				5, 8, 5, 14, 12, 11, 16, 15,
				14, 20, 20, 20, 22, 22, 22, 25,
				25, 25, 28, 28, 28, 33, 33, 33,
				33, 33, 33, 33, 36, 36, 36, 36,
				36, 36, 36, 37, 38, 39, 40, 43,
				44, 45, 46, 47, 50, 51, 52, 53,
				54, 55, 56, 57, 58, 59, 60
			});
			// Unavailable keeps games on their "no avatar data" path (no skeleton, cameras unaffected)
			State = AvatarRendererState.Unavailable;
			LightColor = Vector3.Zero;
			LightDirection = Vector3.Zero;
			AmbientLightColor = Vector3.Zero;
			bodyColor = ColorFor(avatarDescription);
		}

		#endregion

		#region Public Methods

		public void Draw(
			IAvatarAnimation animation
		) {
			DrawStandIn();
		}

		public void Draw(
			IList<Matrix> bones,
			AvatarExpression expression
		) {
			DrawStandIn();
		}

		public void Dispose()
		{
			IsDisposed = true;
		}

		#endregion

		#region Stand-in Figure

		/// <summary>Same colour on every PC for the same avatar (the description travels with the player).</summary>
		private static Color ColorFor(AvatarDescription d)
		{
			uint h = 2166136261;
			try
			{
				if (d != null)
				{
					foreach (byte b in d.Description)
					{
						h = (h ^ b) * 16777619;
					}
				}
			}
			catch
			{
			}
			float hue = (h % 360) / 60.0f;
			int i = (int) hue;
			float f = hue - i;
			float v = 0.85f, s = 0.65f;
			float p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
			switch (i % 6)
			{
				case 0: return new Color(v, t, p);
				case 1: return new Color(q, v, p);
				case 2: return new Color(p, v, t);
				case 3: return new Color(p, q, v);
				case 4: return new Color(t, p, v);
				default: return new Color(v, p, q);
			}
		}

		private void DrawStandIn()
		{
			if (IsDisposed)
			{
				return;
			}
			GraphicsDevice device = GamerServicesDispatcher.GraphicsDevice;
			if (device == null || device.IsDisposed)
			{
				return;
			}

			// Don't draw the local player's own figure around their camera (first person view)
			Matrix inverseView;
			try
			{
				inverseView = Matrix.Invert(View);
			}
			catch
			{
				return;
			}
			Vector3 eye = inverseView.Translation;
			Vector3 feet = World.Translation;
			float scale = World.Up.Length();
			if (scale <= 0.0001f) scale = 1.0f;
			Vector2 flat = new Vector2(eye.X - feet.X, eye.Z - feet.Z);
			if (flat.Length() < 0.6f * scale && eye.Y > feet.Y - 0.2f * scale && eye.Y < feet.Y + 2.2f * scale)
			{
				return;
			}

			if (figure == null)
			{
				figure = BuildFigure(bodyColor);
			}
			if (effect == null || effectDevice != device || effect.IsDisposed)
			{
				effect = new BasicEffect(device);
				effect.VertexColorEnabled = true;
				effect.LightingEnabled = false;
				effect.TextureEnabled = false;
				effectDevice = device;
			}
			effect.World = World;
			effect.View = View;
			effect.Projection = Projection;

			BlendState blend = device.BlendState;
			DepthStencilState depth = device.DepthStencilState;
			RasterizerState raster = device.RasterizerState;
			try
			{
				device.BlendState = BlendState.Opaque;
				device.DepthStencilState = DepthStencilState.Default;
				device.RasterizerState = RasterizerState.CullNone;
				foreach (EffectPass pass in effect.CurrentTechnique.Passes)
				{
					pass.Apply();
					device.DrawUserPrimitives(PrimitiveType.TriangleList, figure, 0, figure.Length / 3);
				}
			}
			catch
			{
			}
			finally
			{
				device.BlendState = blend;
				device.DepthStencilState = depth;
				device.RasterizerState = raster;
			}
		}

		/// <summary>A blocky person about 1.75 units tall, feet at the origin, facing +Z like an avatar.</summary>
		private static VertexPositionColor[] BuildFigure(Color body)
		{
			List<VertexPositionColor> v = new List<VertexPositionColor>();
			Color skin = new Color(240, 200, 160);
			Color legs = new Color(50, 60, 90);
			Color shoes = new Color(40, 30, 25);
			Color eyes = new Color(25, 25, 30);
			Color hair = new Color(70, 45, 25);

			AddBox(v, new Vector3(-0.11f, 0.05f, 0.02f), new Vector3(0.19f, 0.10f, 0.28f), shoes);
			AddBox(v, new Vector3(0.11f, 0.05f, 0.02f), new Vector3(0.19f, 0.10f, 0.28f), shoes);
			AddBox(v, new Vector3(-0.11f, 0.47f, 0.0f), new Vector3(0.18f, 0.74f, 0.20f), legs);
			AddBox(v, new Vector3(0.11f, 0.47f, 0.0f), new Vector3(0.18f, 0.74f, 0.20f), legs);
			AddBox(v, new Vector3(0.0f, 1.13f, 0.0f), new Vector3(0.48f, 0.58f, 0.26f), body);
			AddBox(v, new Vector3(-0.32f, 1.12f, 0.0f), new Vector3(0.14f, 0.56f, 0.16f), body);
			AddBox(v, new Vector3(0.32f, 1.12f, 0.0f), new Vector3(0.14f, 0.56f, 0.16f), body);
			AddBox(v, new Vector3(-0.32f, 0.78f, 0.0f), new Vector3(0.12f, 0.12f, 0.14f), skin);
			AddBox(v, new Vector3(0.32f, 0.78f, 0.0f), new Vector3(0.12f, 0.12f, 0.14f), skin);
			AddBox(v, new Vector3(0.0f, 1.48f, 0.0f), new Vector3(0.12f, 0.10f, 0.12f), skin);
			AddBox(v, new Vector3(0.0f, 1.63f, 0.0f), new Vector3(0.30f, 0.30f, 0.30f), skin);
			AddBox(v, new Vector3(0.0f, 1.78f, -0.01f), new Vector3(0.32f, 0.06f, 0.32f), hair);
			AddBox(v, new Vector3(-0.07f, 1.66f, 0.152f), new Vector3(0.05f, 0.05f, 0.01f), eyes);
			AddBox(v, new Vector3(0.07f, 1.66f, 0.152f), new Vector3(0.05f, 0.05f, 0.01f), eyes);
			return v.ToArray();
		}

		private static void AddBox(List<VertexPositionColor> v, Vector3 center, Vector3 size, Color color)
		{
			Vector3 h = size * 0.5f;
			Vector3[] c = new Vector3[8];
			for (int i = 0; i < 8; i += 1)
			{
				c[i] = center + new Vector3(
					(i & 1) != 0 ? h.X : -h.X,
					(i & 2) != 0 ? h.Y : -h.Y,
					(i & 4) != 0 ? h.Z : -h.Z
				);
			}
			// faces with simple fixed shading so the shape reads without lighting
			AddQuad(v, c[2], c[3], c[7], c[6], Shade(color, 1.00f)); // top
			AddQuad(v, c[0], c[4], c[5], c[1], Shade(color, 0.55f)); // bottom
			AddQuad(v, c[4], c[6], c[7], c[5], Shade(color, 0.92f)); // front (+Z)
			AddQuad(v, c[1], c[3], c[2], c[0], Shade(color, 0.70f)); // back
			AddQuad(v, c[0], c[2], c[6], c[4], Shade(color, 0.80f)); // left
			AddQuad(v, c[5], c[7], c[3], c[1], Shade(color, 0.80f)); // right
		}

		private static Color Shade(Color c, float k)
		{
			return new Color((int) (c.R * k), (int) (c.G * k), (int) (c.B * k), 255);
		}

		private static void AddQuad(List<VertexPositionColor> v, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
		{
			v.Add(new VertexPositionColor(a, color));
			v.Add(new VertexPositionColor(b, color));
			v.Add(new VertexPositionColor(c, color));
			v.Add(new VertexPositionColor(a, color));
			v.Add(new VertexPositionColor(c, color));
			v.Add(new VertexPositionColor(d, color));
		}

		#endregion
	}
}
