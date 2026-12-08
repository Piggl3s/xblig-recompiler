using System.Collections.Generic;
// XNA 3.x -> XNA 4.0 compatibility shims.
// XbligPort redirects calls that no longer exist in XNA 4.0 (or whose behaviour changed) to the static
// methods below. Naming convention:  <DeclaringType>_<Method>  (instance methods take the object as the
// first parameter; constructors are <Type>_ctor and return the new value; properties are <Type>_get_<Name>).
using System;
using System.IO;
using System.Reflection;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Storage;
using Microsoft.Xna.Framework.GamerServices;

namespace Microsoft.Xna.Framework.Graphics
{
    /// <summary>XNA 3.x sprite blend modes (removed in XNA 4.0).</summary>
    public enum SpriteBlendMode { None = 0, AlphaBlend = 1, Additive = 2 }

    /// <summary>XNA 3.x texture usage flags (removed in XNA 4.0).</summary>
    [Flags]
    public enum TextureUsage { None = 0, AutoGenerateMipMap = 0x400, Linear = 0x40000000, Tiled = unchecked((int)0x80000000) }

    /// <summary>XNA 3.x texture that receives a copy of the back buffer (removed in XNA 4.0).</summary>
    public class ResolveTexture2D : RenderTarget2D
    {
        public ResolveTexture2D(GraphicsDevice graphicsDevice, int width, int height, int numberLevels, SurfaceFormat format)
            : base(graphicsDevice, width, height, numberLevels != 1, XbligCompat.Xna3.MapFormat((int)format), DepthFormat.None) { }
    }

    /// <summary>XNA 3.x render-state save option (removed in XNA 4.0; state is no longer saved).</summary>
    public enum SaveStateMode { None = 0, SaveState = 1 }
    /// <summary>XNA 3.x BasicEffect light (XNA 4.0 renamed it DirectionalLight); wraps the real one.</summary>
    public sealed class BasicDirectionalLight
    {
        readonly DirectionalLight light;
        internal BasicDirectionalLight(DirectionalLight light) { this.light = light; }
        public Microsoft.Xna.Framework.Vector3 Direction { get { return light.Direction; } set { light.Direction = value; } }
        public Microsoft.Xna.Framework.Vector3 DiffuseColor { get { return light.DiffuseColor; } set { light.DiffuseColor = value; } }
        public Microsoft.Xna.Framework.Vector3 SpecularColor { get { return light.SpecularColor; } set { light.SpecularColor = value; } }
        public bool Enabled { get { return light.Enabled; } set { light.Enabled = value; } }
    }
    /// <summary>XNA 3.x shader model request (GraphicsDeviceManager.MinimumVertex/PixelShaderProfile); no effect on PC.</summary>
    /// <summary>
    /// XNA 3.x DisplayMode was a struct; XNA 4.0/FNA made it a class, so XNA 3.x code that stores or passes one
    /// (a value type in its signatures) is retargeted to this struct instead.
    /// </summary>
    public struct Xna3DisplayMode
    {
        int width, height, refreshRate;
        SurfaceFormat format;
        public Xna3DisplayMode(int width, int height, int refreshRate, SurfaceFormat format)
        { this.width = width; this.height = height; this.refreshRate = refreshRate; this.format = format; }
        public static Xna3DisplayMode From(DisplayMode m)
        {
            // Display modes are 32-bit colour; report it with XNA 3.x numbering (Color = 1) as the game expects.
            var xna3Color = (SurfaceFormat)1;
            return m == null ? new Xna3DisplayMode(1280, 720, 60, xna3Color) : new Xna3DisplayMode(m.Width, m.Height, 60, xna3Color);
        }
        public int Width { get { return width; } }
        public int Height { get { return height; } }
        public int RefreshRate { get { return refreshRate; } }
        public SurfaceFormat Format { get { return format; } }
        public float AspectRatio { get { return height == 0 ? 0f : (float)width / height; } }
        public Rectangle TitleSafeArea { get { return new Rectangle(0, 0, width, height); } }
        public override bool Equals(object obj) { return obj is Xna3DisplayMode o && this == o; }
        public override int GetHashCode() { return width ^ (height << 12) ^ ((int)format << 24); }
        public override string ToString() { return "{Width:" + width + " Height:" + height + " Format:" + format + " RefreshRate:" + refreshRate + "}"; }
        public static bool operator ==(Xna3DisplayMode a, Xna3DisplayMode b)
        { return a.width == b.width && a.height == b.height && a.format == b.format && a.refreshRate == b.refreshRate; }
        public static bool operator !=(Xna3DisplayMode a, Xna3DisplayMode b) { return !(a == b); }
    }

    /// <summary>XNA 3.x DisplayModeCollection was a struct too (see Xna3DisplayMode).</summary>
    public struct Xna3DisplayModeCollection : IEnumerable<Xna3DisplayMode>
    {
        readonly DisplayModeCollection modes;
        public Xna3DisplayModeCollection(DisplayModeCollection modes) { this.modes = modes; }
        public IEnumerator<Xna3DisplayMode> GetEnumerator()
        {
            var list = new List<Xna3DisplayMode>();
            if (modes != null) foreach (var m in modes) list.Add(Xna3DisplayMode.From(m));
            if (list.Count == 0) list.Add(Xna3DisplayMode.From(null));
            return list.GetEnumerator();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() { return GetEnumerator(); }
        /// <summary>Modes of one (XNA 3.x numbered) surface format; desktop modes are all 32-bit colour.</summary>
        public IEnumerable<Xna3DisplayMode> this[SurfaceFormat format]
        {
            get
            {
                var list = new List<Xna3DisplayMode>();
                if (XbligCompat.Xna3.MapFormat((int)format) == SurfaceFormat.Color) foreach (var m in this) list.Add(m);
                return list;
            }
        }
    }

    public enum ShaderProfile
    {
        PS_1_1, PS_1_2, PS_1_3, PS_1_4, PS_2_0, PS_2_A, PS_2_B, PS_2_SW, PS_3_0, XPS_3_0,
        VS_1_1, VS_2_0, VS_2_A, VS_2_SW, VS_3_0, XVS_3_0, Unknown
    }

    /// <summary>XNA 3.x separate depth buffer. In XNA 4.0 every render target carries its own depth buffer,
    /// so this object only remembers its size.</summary>
    public class DepthStencilBuffer : IDisposable
    {
        public DepthStencilBuffer(GraphicsDevice graphicsDevice, int width, int height, DepthFormat format) { Width = width; Height = height; Format = format; }
        public DepthStencilBuffer(GraphicsDevice graphicsDevice, int width, int height, DepthFormat format, MultiSampleType multiSampleType, int multiSampleQuality) : this(graphicsDevice, width, height, format)
        { MultiSampleType = multiSampleType; MultiSampleQuality = multiSampleQuality; }
        public DepthFormat Format { get; private set; }
        public MultiSampleType MultiSampleType { get; private set; }
        public int MultiSampleQuality { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public bool IsDisposed { get; private set; }
        public void Dispose() { IsDisposed = true; }
    }

    /// <summary>XNA 3.x device type (removed in XNA 4.0).</summary>
    public enum DeviceType { Hardware = 1, Reference = 2, NullReference = 4 }

    /// <summary>XNA 3.x vertex element tessellation method (removed in XNA 4.0).</summary>
    public enum VertexElementMethod { Default = 0, UV = 4, LookUp = 5, LookUpPresampled = 6 }

    /// <summary>XNA 3.x multisample enum (removed in XNA 4.0).</summary>
    public enum MultiSampleType { None = 0, NonMaskable = 1, TwoSamples = 2, FourSamples = 4, EightSamples = 8, SixteenSamples = 16 }

    /// <summary>XNA 3.x user clip plane. Not supported by XNA 4.0 / FNA; settings are accepted and ignored.</summary>
    public sealed class ClipPlane
    {
        public Plane Plane { get; set; }
        public bool IsEnabled { get; set; }
    }

    public sealed class ClipPlaneCollection
    {
        readonly ClipPlane[] planes = new ClipPlane[32];
        public ClipPlane this[int index] { get { return planes[index] ?? (planes[index] = new ClipPlane()); } }
        public void DisableAll() { foreach (var p in planes) if (p != null) p.IsEnabled = false; }
    }

    /// <summary>XNA 3.x mutable render state, mapped onto XNA 4.0 state objects.</summary>
    public sealed class RenderState
    {
        readonly GraphicsDevice device;
        internal RenderState(GraphicsDevice device) { this.device = device; }

        // XNA 3 defaults: depth test and depth write on
        bool depthEnable = true, depthWrite = true;
        CompareFunction depthFunc = CompareFunction.LessEqual;   // XNA 4.0 value
        static readonly Dictionary<int, DepthStencilState> depthStates = new Dictionary<int, DepthStencilState>();
        void ApplyDepth()
        {
            if (depthFunc == CompareFunction.LessEqual)
            {
                device.DepthStencilState = !depthEnable ? DepthStencilState.None : depthWrite ? DepthStencilState.Default : DepthStencilState.DepthRead;
                return;
            }
            int key = (depthEnable ? 1 : 0) | (depthWrite ? 2 : 0) | ((int)depthFunc << 2);
            DepthStencilState st;
            if (!depthStates.TryGetValue(key, out st))
                depthStates[key] = st = new DepthStencilState { DepthBufferEnable = depthEnable, DepthBufferWriteEnable = depthWrite, DepthBufferFunction = depthFunc };
            device.DepthStencilState = st;
        }
        // XNA 3 CompareFunction followed Direct3D 9: Never=1, Less, Equal, LessEqual, Greater, NotEqual, GreaterEqual, Always=8
        static readonly CompareFunction[] cmp3to4 = { CompareFunction.Always, CompareFunction.Never, CompareFunction.Less, CompareFunction.Equal,
            CompareFunction.LessEqual, CompareFunction.Greater, CompareFunction.NotEqual, CompareFunction.GreaterEqual, CompareFunction.Always };
        public CompareFunction DepthBufferFunction
        {
            get { int i = Array.IndexOf(cmp3to4, depthFunc, 1); return (CompareFunction)(i < 0 ? 4 : i); }
            set { int i = (int)value; depthFunc = i >= 0 && i < cmp3to4.Length ? cmp3to4[i] : CompareFunction.LessEqual; ApplyDepth(); }
        }
        public bool DepthBufferEnable { get { return depthEnable; } set { depthEnable = value; ApplyDepth(); } }
        public bool DepthBufferWriteEnable { get { return depthWrite; } set { depthWrite = value; ApplyDepth(); } }
        /// <summary>XNA 3 values: None=1, CullClockwiseFace=2, CullCounterClockwiseFace=3.</summary>
        public CullMode CullMode
        {
            get { return (CullMode)((int)device.RasterizerState.CullMode + 1); }
            set
            {
                int v = (int)value;
                device.RasterizerState = v == 1 ? RasterizerState.CullNone : v == 2 ? RasterizerState.CullClockwise : RasterizerState.CullCounterClockwise;
            }
        }
        // ---- blending. XNA 3 kept separate settings; XNA 4.0 has immutable BlendState objects, so the
        // settings are mirrored here and turned into a (cached) BlendState whenever one changes.
        // XNA 3 enums followed Direct3D 9 numbering (Blend: Zero=1, One=2 ...; BlendFunction: Add=1 ...),
        // which differs from XNA 4.0's, so values are translated both ways.
        static readonly Blend[] blend3to4 = { Blend.One, Blend.Zero, Blend.One, Blend.SourceColor, Blend.InverseSourceColor,
            Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.DestinationAlpha, Blend.InverseDestinationAlpha,
            Blend.DestinationColor, Blend.InverseDestinationColor, Blend.SourceAlphaSaturation,
            Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.BlendFactor, Blend.InverseBlendFactor };
        static Blend B4(Blend v3) { int i = (int)v3; return i >= 0 && i < blend3to4.Length ? blend3to4[i] : Blend.One; }
        static Blend B3(Blend v4) { int i = Array.IndexOf(blend3to4, v4, 1); return (Blend)(i < 0 ? 2 : i); }
        static readonly BlendFunction[] func3to4 = { BlendFunction.Add, BlendFunction.Add, BlendFunction.Subtract,
            BlendFunction.ReverseSubtract, BlendFunction.Min, BlendFunction.Max };
        static BlendFunction F4(BlendFunction v3) { int i = (int)v3; return i >= 0 && i < func3to4.Length ? func3to4[i] : BlendFunction.Add; }
        static BlendFunction F3(BlendFunction v4) { int i = Array.IndexOf(func3to4, v4, 1); return (BlendFunction)(i < 0 ? 1 : i); }

        bool blendOn, separateAlpha;
        Blend src = Blend.One, dst = Blend.Zero, asrc = Blend.One, adst = Blend.Zero;
        BlendFunction func = BlendFunction.Add, afunc = BlendFunction.Add;
        ColorWriteChannels writeMask = ColorWriteChannels.All;
        Color blendFactor = Color.White;
        BlendState applied;
        readonly Dictionary<string, BlendState> cache = new Dictionary<string, BlendState>();

        /// <summary>Picks up state set by other code (SpriteBatch, game BlendState objects) before changing one setting.</summary>
        void SyncBlend()
        {
            var b = device.BlendState;
            if (b == null || ReferenceEquals(b, applied)) return;
            src = b.ColorSourceBlend; dst = b.ColorDestinationBlend; func = b.ColorBlendFunction;
            asrc = b.AlphaSourceBlend; adst = b.AlphaDestinationBlend; afunc = b.AlphaBlendFunction;
            separateAlpha = asrc != src || adst != dst || afunc != func;
            blendOn = !(src == Blend.One && dst == Blend.Zero && func == BlendFunction.Add);
            writeMask = b.ColorWriteChannels; blendFactor = b.BlendFactor;
        }
        void ApplyBlend()
        {
            Blend s = blendOn ? src : Blend.One, d = blendOn ? dst : Blend.Zero;
            BlendFunction f = blendOn ? func : BlendFunction.Add;
            Blend sa = blendOn && separateAlpha ? asrc : s, da = blendOn && separateAlpha ? adst : d;
            BlendFunction fa = blendOn && separateAlpha ? afunc : f;
            string key = string.Join(",", (int)s, (int)d, (int)f, (int)sa, (int)da, (int)fa, (int)writeMask, blendFactor.PackedValue);
            BlendState st;
            if (!cache.TryGetValue(key, out st))
                cache[key] = st = new BlendState
                {
                    ColorSourceBlend = s, ColorDestinationBlend = d, ColorBlendFunction = f,
                    AlphaSourceBlend = sa, AlphaDestinationBlend = da, AlphaBlendFunction = fa,
                    ColorWriteChannels = writeMask, BlendFactor = blendFactor,
                };
            applied = st;
            device.BlendState = st;
        }
        public bool AlphaBlendEnable { get { SyncBlend(); return blendOn; } set { SyncBlend(); blendOn = value; ApplyBlend(); } }
        public Blend SourceBlend { get { SyncBlend(); return B3(src); } set { SyncBlend(); src = B4(value); ApplyBlend(); } }
        public Blend DestinationBlend { get { SyncBlend(); return B3(dst); } set { SyncBlend(); dst = B4(value); ApplyBlend(); } }
        public BlendFunction BlendFunction { get { SyncBlend(); return F3(func); } set { SyncBlend(); func = F4(value); ApplyBlend(); } }
        public bool SeparateAlphaBlendEnabled { get { SyncBlend(); return separateAlpha; } set { SyncBlend(); separateAlpha = value; ApplyBlend(); } }
        public Blend AlphaSourceBlend { get { SyncBlend(); return B3(asrc); } set { SyncBlend(); asrc = B4(value); ApplyBlend(); } }
        public Blend AlphaDestinationBlend { get { SyncBlend(); return B3(adst); } set { SyncBlend(); adst = B4(value); ApplyBlend(); } }
        public BlendFunction AlphaBlendOperation { get { SyncBlend(); return F3(afunc); } set { SyncBlend(); afunc = F4(value); ApplyBlend(); } }
        public ColorWriteChannels ColorWriteChannels { get { SyncBlend(); return writeMask; } set { SyncBlend(); writeMask = value; ApplyBlend(); } }
        public Color BlendFactor { get { SyncBlend(); return blendFactor; } set { SyncBlend(); blendFactor = value; ApplyBlend(); } }

        // ---- settings XNA 4.0 / PC shaders have no fixed-function equivalent for; accepted and remembered.
        public bool AlphaTestEnable { get; set; }
        public CompareFunction AlphaFunction { get; set; }
        public int ReferenceAlpha { get; set; }
        public bool FogEnable { get; set; }
        public bool PointSpriteEnable { get; set; }
        public float PointSize { get; set; }

        public bool ScissorTestEnable
        {
            get { return device.RasterizerState.ScissorTestEnable; }
            set
            {
                var r = device.RasterizerState;
                if (r.ScissorTestEnable == value) return;
                device.RasterizerState = new RasterizerState { CullMode = r.CullMode, FillMode = r.FillMode, DepthBias = r.DepthBias,
                    SlopeScaleDepthBias = r.SlopeScaleDepthBias, MultiSampleAntiAlias = r.MultiSampleAntiAlias, ScissorTestEnable = value };
            }
        }
    }

    /// <summary>XNA 3.x effect pool (shared effect parameters). FNA has none; effects simply do not share.</summary>
    public sealed class EffectPool : IDisposable
    {
        public EffectPool() { }
        public void Dispose() { }
    }

    /// <summary>
    /// XNA 3.x vertex stream (device.Vertices[n]). XNA 4.0 ties the vertex layout to the vertex buffer, so a
    /// stream remembers its buffer and the device's current VertexDeclaration and binds them together.
    /// </summary>
    public sealed class VertexStream
    {
        internal readonly GraphicsDevice Device;
        internal VertexBuffer Buffer;
        internal int OffsetInBytes, Stride;
        internal VertexStream(GraphicsDevice device) { Device = device; }
        public VertexBuffer VertexBuffer { get { return Buffer; } }
        public void SetSource(VertexBuffer vb, int offsetInBytes, int vertexStride)
        {
            Buffer = vb; OffsetInBytes = offsetInBytes; Stride = vertexStride;
            XbligCompat.Xna3.BindVertices(Device);
        }
    }

    public sealed class VertexStreamCollection
    {
        readonly VertexStream[] streams;
        internal VertexStreamCollection(GraphicsDevice device)
        {
            streams = new VertexStream[16];
            for (int i = 0; i < streams.Length; i++) streams[i] = new VertexStream(device);
        }
        public VertexStream this[int index] { get { return streams[index]; } }
    }

}

namespace XbligCompat
{
    public static class Xna3
    {
        // ---------------- SpriteBatch ----------------
        // XNA 3.x textures and colours are not premultiplied, so "AlphaBlend" must map to NonPremultiplied.
        static BlendState Blend(SpriteBlendMode m)
        {
            switch (m)
            {
                case SpriteBlendMode.None: return BlendState.Opaque;
                case SpriteBlendMode.Additive: return BlendState.Additive;
                default: return BlendState.NonPremultiplied;
            }
        }

        public static void SpriteBatch_Begin(SpriteBatch sb)
        { sb.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied); }

        public static void SpriteBatch_Begin(SpriteBatch sb, SpriteBlendMode blend)
        { sb.Begin(SpriteSortMode.Deferred, Blend(blend)); }

        public static void SpriteBatch_Begin(SpriteBatch sb, SpriteBlendMode blend, SpriteSortMode sort, SaveStateMode save)
        { sb.Begin(sort, Blend(blend)); }

        public static void SpriteBatch_Begin(SpriteBatch sb, SpriteBlendMode blend, SpriteSortMode sort, SaveStateMode save, Matrix transform)
        { sb.Begin(sort, Blend(blend), null, null, null, null, transform); }

        // ---------------- Textures ----------------
        /// <summary>XNA 3.x SurfaceFormat numbering -> XNA 4.0 SurfaceFormat.</summary>
        public static SurfaceFormat MapFormat(int xna3)
        {
            switch (xna3)
            {
                case 1: case 2: case 4: case 5: return SurfaceFormat.Color;
                case 9: return SurfaceFormat.Bgr565;
                case 10: case 11: return SurfaceFormat.Bgra5551;
                case 12: case 13: return SurfaceFormat.Bgra4444;
                case 15: return SurfaceFormat.Alpha8;
                case 18: return SurfaceFormat.NormalizedByte2;
                case 19: return SurfaceFormat.NormalizedByte4;
                case 22: return SurfaceFormat.Single;
                case 23: return SurfaceFormat.Vector2;
                case 24: return SurfaceFormat.Vector4;
                case 25: return SurfaceFormat.HalfSingle;
                case 26: return SurfaceFormat.HalfVector2;
                case 27: return SurfaceFormat.HalfVector4;
                case 28: return SurfaceFormat.Dxt1;
                case 29: case 30: return SurfaceFormat.Dxt3;
                case 31: case 32: return SurfaceFormat.Dxt5;
                case 6: return SurfaceFormat.Rgba1010102;
                case 7: return SurfaceFormat.Rg32;
                case 8: return SurfaceFormat.Rgba64;
                default: return SurfaceFormat.Color;
            }
        }

        public static Texture2D Texture2D_ctor(GraphicsDevice device, int width, int height, int numberLevels, TextureUsage usage, SurfaceFormat format)
        {
            bool mip = numberLevels != 1 || (usage & TextureUsage.AutoGenerateMipMap) != 0;
            return new Texture2D(device, width, height, mip, MapFormat((int)format));
        }

        public static Texture2D Texture2D_ctor(GraphicsDevice device, int width, int height)
        { return new Texture2D(device, width, height); }

        // ---------------- Render targets ----------------
        static Color[] backBufferCopy;

        /// <summary>XNA 3.x copied the back buffer into a texture; XNA 4.0 can only read it back.</summary>
        public static void GraphicsDevice_ResolveBackBuffer(GraphicsDevice device, ResolveTexture2D target)
        {
            PresentationParameters pp = device.PresentationParameters;
            int w = Math.Min(pp.BackBufferWidth, target.Width), h = Math.Min(pp.BackBufferHeight, target.Height);
            int n = pp.BackBufferWidth * pp.BackBufferHeight;
            if (backBufferCopy == null || backBufferCopy.Length != n) backBufferCopy = new Color[n];
            device.GetBackBufferData(backBufferCopy);
            if (w == target.Width && h == target.Height && pp.BackBufferWidth == w)
                target.SetData(backBufferCopy);
            else
                target.SetData(0, new Rectangle(0, 0, w, h), backBufferCopy, 0, w * h);
        }

        // XNA 3.x used separate DepthStencilBuffer objects; give every render target a depth buffer instead.
        public static RenderTarget2D RenderTarget2D_ctor(GraphicsDevice device, int width, int height, int numberLevels, SurfaceFormat format)
        { return new RenderTarget2D(device, width, height, numberLevels != 1, MapFormat((int)format), DepthFormat.Depth24Stencil8); }

        public static RenderTarget2D RenderTarget2D_ctor(GraphicsDevice device, int width, int height, int numberLevels, SurfaceFormat format, RenderTargetUsage usage)
        { return new RenderTarget2D(device, width, height, numberLevels != 1, MapFormat((int)format), DepthFormat.Depth24Stencil8, 0, usage); }

        public static RenderTarget2D RenderTarget2D_ctor(GraphicsDevice device, int width, int height, int numberLevels, SurfaceFormat format, MultiSampleType multiSampleType, int multiSampleQuality)
        { return new RenderTarget2D(device, width, height, numberLevels != 1, MapFormat((int)format), DepthFormat.Depth24Stencil8); }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, DepthStencilBuffer> currentDepth = new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, DepthStencilBuffer>();
        public static DepthStencilBuffer GraphicsDevice_get_DepthStencilBuffer(GraphicsDevice device)
        {
            DepthStencilBuffer d;
            if (!currentDepth.TryGetValue(device, out d))
            {
                d = new DepthStencilBuffer(device, device.PresentationParameters.BackBufferWidth, device.PresentationParameters.BackBufferHeight, DepthFormat.Depth24Stencil8);
                currentDepth.Add(device, d);
            }
            return d;
        }
        public static void GraphicsDevice_set_DepthStencilBuffer(GraphicsDevice device, DepthStencilBuffer value) { }

        // ---------------- Render / sampler / clip state ----------------
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, RenderState> renderStates = new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, RenderState>();
        public static RenderState GraphicsDevice_get_RenderState(GraphicsDevice device)
        { return renderStates.GetValue(device, d => new RenderState(d)); }

        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, ClipPlaneCollection> clipPlanes = new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, ClipPlaneCollection>();
        public static ClipPlaneCollection GraphicsDevice_get_ClipPlanes(GraphicsDevice device)
        { return clipPlanes.GetValue(device, d => new ClipPlaneCollection()); }

        // XNA 3.x sampler states were mutable objects owned by the device; XNA 4.0 ones are immutable once bound.
        // Hand out a copy that remembers its slot, and re-bind a fresh copy whenever a property is changed.
        sealed class Slot { public SamplerStateCollection Owner; public int Index; }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SamplerState, Slot> slots = new System.Runtime.CompilerServices.ConditionalWeakTable<SamplerState, Slot>();
        static SamplerState Copy(SamplerState s)
        {
            return new SamplerState
            {
                AddressU = s.AddressU, AddressV = s.AddressV, AddressW = s.AddressW, Filter = s.Filter,
                MaxAnisotropy = s.MaxAnisotropy, MaxMipLevel = s.MaxMipLevel, MipMapLevelOfDetailBias = s.MipMapLevelOfDetailBias
            };
        }
        public static SamplerState SamplerStateCollection_get_Item(SamplerStateCollection c, int index)
        {
            var copy = Copy(c[index] ?? SamplerState.LinearWrap);
            slots.Add(copy, new Slot { Owner = c, Index = index });
            return copy;
        }
        static void Change(SamplerState s, Action<SamplerState> change)
        {
            Slot slot;
            if (!slots.TryGetValue(s, out slot)) { try { change(s); } catch (InvalidOperationException) { } return; }
            var n = Copy(slot.Owner[slot.Index] ?? s);
            change(n);
            slot.Owner[slot.Index] = n;
        }
        /// <summary>XNA 3 values: Wrap=1, Mirror=2, Clamp=3, Border=4, MirrorOnce=5.</summary>
        static TextureAddressMode Addr(TextureAddressMode m)
        {
            switch ((int)m) { case 2: case 5: return TextureAddressMode.Mirror; case 3: case 4: return TextureAddressMode.Clamp; default: return TextureAddressMode.Wrap; }
        }
        public static void SamplerState_set_AddressU(SamplerState s, TextureAddressMode m) { Change(s, n => n.AddressU = Addr(m)); }
        public static void SamplerState_set_AddressV(SamplerState s, TextureAddressMode m) { Change(s, n => n.AddressV = Addr(m)); }
        public static void SamplerState_set_AddressW(SamplerState s, TextureAddressMode m) { Change(s, n => n.AddressW = Addr(m)); }

        // XNA 3 had separate MinFilter / MagFilter / MipFilter (None=0, Point=1, Linear=2, Anisotropic=3,
        // PyramidalQuad=6, GaussianQuad=7); XNA 4.0 has one combined Filter. Split it, change one part, recombine.
        static void SplitFilter(TextureFilter f, out bool minLin, out bool magLin, out bool mipLin, out bool aniso)
        {
            aniso = f == TextureFilter.Anisotropic;
            switch (f)
            {
                case TextureFilter.Point: minLin = false; magLin = false; mipLin = false; break;
                case TextureFilter.LinearMipPoint: minLin = true; magLin = true; mipLin = false; break;
                case TextureFilter.PointMipLinear: minLin = false; magLin = false; mipLin = true; break;
                case TextureFilter.MinLinearMagPointMipLinear: minLin = true; magLin = false; mipLin = true; break;
                case TextureFilter.MinLinearMagPointMipPoint: minLin = true; magLin = false; mipLin = false; break;
                case TextureFilter.MinPointMagLinearMipLinear: minLin = false; magLin = true; mipLin = true; break;
                case TextureFilter.MinPointMagLinearMipPoint: minLin = false; magLin = true; mipLin = false; break;
                default: minLin = true; magLin = true; mipLin = true; break;   // Linear, Anisotropic
            }
        }
        static TextureFilter JoinFilter(bool minLin, bool magLin, bool mipLin, bool aniso)
        {
            if (aniso) return TextureFilter.Anisotropic;
            if (minLin && magLin) return mipLin ? TextureFilter.Linear : TextureFilter.LinearMipPoint;
            if (!minLin && !magLin) return mipLin ? TextureFilter.PointMipLinear : TextureFilter.Point;
            if (minLin) return mipLin ? TextureFilter.MinLinearMagPointMipLinear : TextureFilter.MinLinearMagPointMipPoint;
            return mipLin ? TextureFilter.MinPointMagLinearMipLinear : TextureFilter.MinPointMagLinearMipPoint;
        }
        static bool IsLinear3(TextureFilter v3) { return (int)v3 >= 2; }          // Linear, Anisotropic and the quad filters
        static TextureFilter Xna3Filter(bool linear, bool aniso) { return (TextureFilter)(aniso ? 3 : linear ? 2 : 1); }
        enum FilterPart { Min, Mag, Mip }
        static void SetFilter(SamplerState s, FilterPart part, TextureFilter v3)
        {
            Change(s, n =>
            {
                bool mi, ma, mp, an;
                SplitFilter(n.Filter, out mi, out ma, out mp, out an);
                bool lin = IsLinear3(v3);
                if (part == FilterPart.Min) mi = lin; else if (part == FilterPart.Mag) ma = lin; else mp = lin;
                an = part != FilterPart.Mip && (int)v3 == 3 || an && part == FilterPart.Mip;
                n.Filter = JoinFilter(mi, ma, mp, an);
            });
        }
        static TextureFilter GetFilter(SamplerState s, FilterPart part)
        {
            bool mi, ma, mp, an;
            SplitFilter(s.Filter, out mi, out ma, out mp, out an);
            return Xna3Filter(part == FilterPart.Min ? mi : part == FilterPart.Mag ? ma : mp, an && part != FilterPart.Mip);
        }
        public static void SamplerState_set_MinFilter(SamplerState s, TextureFilter f) { SetFilter(s, FilterPart.Min, f); }
        public static void SamplerState_set_MagFilter(SamplerState s, TextureFilter f) { SetFilter(s, FilterPart.Mag, f); }
        public static void SamplerState_set_MipFilter(SamplerState s, TextureFilter f) { SetFilter(s, FilterPart.Mip, f); }
        public static TextureFilter SamplerState_get_MinFilter(SamplerState s) { return GetFilter(s, FilterPart.Min); }
        public static TextureFilter SamplerState_get_MagFilter(SamplerState s) { return GetFilter(s, FilterPart.Mag); }
        public static TextureFilter SamplerState_get_MipFilter(SamplerState s) { return GetFilter(s, FilterPart.Mip); }
        public static void SamplerState_set_MaxAnisotropy(SamplerState s, int v) { Change(s, n => n.MaxAnisotropy = v); }
        public static void SamplerState_set_MaxMipLevel(SamplerState s, int v) { Change(s, n => n.MaxMipLevel = v); }
        public static void SamplerState_set_MipMapLevelOfDetailBias(SamplerState s, float v) { Change(s, n => n.MipMapLevelOfDetailBias = v); }

        // ---------------- Drawing primitives ----------------
        // XNA 3.x PrimitiveType followed Direct3D 9: PointList=1, LineList=2, LineStrip=3, TriangleList=4,
        // TriangleStrip=5, TriangleFan=6. XNA 4.0 renumbered it (TriangleList=0 ...) and dropped fans, so an XNA 3
        // TriangleList (4) would draw as points. XNA 3 also took the vertex layout from device.VertexDeclaration.
        static PrimitiveType Prim(PrimitiveType p3)
        {
            switch ((int)p3)
            {
                case 1: return PrimitiveType.PointListEXT;
                case 2: return PrimitiveType.LineList;
                case 3: return PrimitiveType.LineStrip;
                case 5: return PrimitiveType.TriangleStrip;
                default: return PrimitiveType.TriangleList;       // 4, and 6 (fans, converted below)
            }
        }
        static bool IsFan(PrimitiveType p3) { return (int)p3 == 6; }
        static VertexDeclaration DeclFor<T>(GraphicsDevice device) where T : struct
        {
            var d = GraphicsDevice_get_VertexDeclaration(device);
            if (d != null) return d;
            object boxed = default(T);
            var vt = boxed as IVertexType;
            if (vt != null) return vt.VertexDeclaration;
            throw new InvalidOperationException("No vertex declaration set for " + typeof(T).Name);
        }

        public static void GraphicsDevice_DrawPrimitives(GraphicsDevice device, PrimitiveType type, int startVertex, int primitiveCount)
        {
            if (IsFan(type))
            {
                var idx = new int[primitiveCount * 3];
                for (int i = 0; i < primitiveCount; i++) { idx[i * 3] = startVertex; idx[i * 3 + 1] = startVertex + i + 1; idx[i * 3 + 2] = startVertex + i + 2; }
                DrawFanIndices(device, idx, startVertex + primitiveCount + 2, primitiveCount);
                return;
            }
            device.DrawPrimitives(Prim(type), startVertex, primitiveCount);
        }
        public static void GraphicsDevice_DrawIndexedPrimitives(GraphicsDevice device, PrimitiveType type, int baseVertex, int minVertexIndex, int numVertices, int startIndex, int primitiveCount)
        {
            device.DrawIndexedPrimitives(Prim(type), baseVertex, minVertexIndex, numVertices, startIndex, primitiveCount);
        }
        /// <summary>Fans from a vertex buffer: draw through a temporary index buffer.</summary>
        static void DrawFanIndices(GraphicsDevice device, int[] idx, int numVertices, int primitiveCount)
        {
            var old = device.Indices;
            using (var ib = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, idx.Length, BufferUsage.WriteOnly))
            {
                ib.SetData(idx);
                device.Indices = ib;
                device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, numVertices, 0, primitiveCount);
                device.Indices = old;
            }
        }

        public static void GraphicsDevice_DrawUserPrimitives<T>(GraphicsDevice device, PrimitiveType type, T[] vertexData, int vertexOffset, int primitiveCount) where T : struct
        {
            var decl = DeclFor<T>(device);
            if (IsFan(type))
            {
                var idx = new int[primitiveCount * 3];
                for (int i = 0; i < primitiveCount; i++) { idx[i * 3] = 0; idx[i * 3 + 1] = i + 1; idx[i * 3 + 2] = i + 2; }
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertexData, vertexOffset, primitiveCount + 2, idx, 0, primitiveCount, decl);
                return;
            }
            device.DrawUserPrimitives(Prim(type), vertexData, vertexOffset, primitiveCount, decl);
        }
        public static void GraphicsDevice_DrawUserIndexedPrimitives<T>(GraphicsDevice device, PrimitiveType type, T[] vertexData, int vertexOffset, int numVertices, short[] indexData, int indexOffset, int primitiveCount) where T : struct
        {
            var decl = DeclFor<T>(device);
            if (IsFan(type))
            {
                var idx = new short[primitiveCount * 3];
                for (int i = 0; i < primitiveCount; i++) { idx[i * 3] = indexData[indexOffset]; idx[i * 3 + 1] = indexData[indexOffset + i + 1]; idx[i * 3 + 2] = indexData[indexOffset + i + 2]; }
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertexData, vertexOffset, numVertices, idx, 0, primitiveCount, decl);
                return;
            }
            device.DrawUserIndexedPrimitives(Prim(type), vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, decl);
        }
        public static void GraphicsDevice_DrawUserIndexedPrimitives<T>(GraphicsDevice device, PrimitiveType type, T[] vertexData, int vertexOffset, int numVertices, int[] indexData, int indexOffset, int primitiveCount) where T : struct
        {
            var decl = DeclFor<T>(device);
            if (IsFan(type))
            {
                var idx = new int[primitiveCount * 3];
                for (int i = 0; i < primitiveCount; i++) { idx[i * 3] = indexData[indexOffset]; idx[i * 3 + 1] = indexData[indexOffset + i + 1]; idx[i * 3 + 2] = indexData[indexOffset + i + 2]; }
                device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertexData, vertexOffset, numVertices, idx, 0, primitiveCount, decl);
                return;
            }
            device.DrawUserIndexedPrimitives(Prim(type), vertexData, vertexOffset, numVertices, indexData, indexOffset, primitiveCount, decl);
        }

        // ---------------- BasicEffect / Effect ----------------
        public static BasicDirectionalLight BasicEffect_get_DirectionalLight0(BasicEffect fx) { return new BasicDirectionalLight(fx.DirectionalLight0); }
        public static BasicDirectionalLight BasicEffect_get_DirectionalLight1(BasicEffect fx) { return new BasicDirectionalLight(fx.DirectionalLight1); }
        public static BasicDirectionalLight BasicEffect_get_DirectionalLight2(BasicEffect fx) { return new BasicDirectionalLight(fx.DirectionalLight2); }
        public static Effect Effect_Clone(Effect effect, GraphicsDevice device) { return effect.Clone(); }

        // ---------------- Avatars ----------------
        // XNA 3.1 gave each signed-in gamer an avatar; there is no Xbox profile on PC, so use a random one per gamer.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SignedInGamer, AvatarDescription> avatars =
            new System.Runtime.CompilerServices.ConditionalWeakTable<SignedInGamer, AvatarDescription>();
        public static AvatarDescription SignedInGamer_get_Avatar(SignedInGamer gamer)
        {
            return avatars.GetValue(gamer, g => AvatarDescription.CreateRandom());
        }
        public static void SignedInGamer_add_AvatarChanged(SignedInGamer gamer, EventHandler<EventArgs> handler) { }
        public static void SignedInGamer_remove_AvatarChanged(SignedInGamer gamer, EventHandler<EventArgs> handler) { }

        // ---------------- GraphicsDeviceManager ----------------
        // XNA 3.x let games demand a minimum shader model; FNA always runs shader model 3, so remember and ignore.
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDeviceManager, ShaderProfileBox> profiles =
            new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDeviceManager, ShaderProfileBox>();
        sealed class ShaderProfileBox { public ShaderProfile Vertex = ShaderProfile.VS_1_1, Pixel = ShaderProfile.PS_1_1; }
        public static void GraphicsDeviceManager_set_MinimumVertexShaderProfile(GraphicsDeviceManager gdm, ShaderProfile p) { profiles.GetOrCreateValue(gdm).Vertex = p; }
        public static void GraphicsDeviceManager_set_MinimumPixelShaderProfile(GraphicsDeviceManager gdm, ShaderProfile p) { profiles.GetOrCreateValue(gdm).Pixel = p; }
        public static ShaderProfile GraphicsDeviceManager_get_MinimumVertexShaderProfile(GraphicsDeviceManager gdm) { return profiles.GetOrCreateValue(gdm).Vertex; }
        public static ShaderProfile GraphicsDeviceManager_get_MinimumPixelShaderProfile(GraphicsDeviceManager gdm) { return profiles.GetOrCreateValue(gdm).Pixel; }

        // ---------------- Viewport ----------------
        /// <summary>
        /// XNA 3.x (notably on Xbox) accepted viewports that XNA 4.0 / FNA reject: zero-sized ones (which drew
        /// nothing) and ones hanging off the edge of the screen. Clamp instead of throwing.
        /// </summary>
        public static void GraphicsDevice_set_Viewport(GraphicsDevice device, Viewport v)
        {
            int tw, th;
            var targets = device.GetRenderTargets();
            if (targets != null && targets.Length > 0 && targets[0].RenderTarget is Texture2D rt) { tw = rt.Width; th = rt.Height; }
            else { tw = device.PresentationParameters.BackBufferWidth; th = device.PresentationParameters.BackBufferHeight; }
            int x = Math.Max(0, Math.Min(v.X, tw - 1)), y = Math.Max(0, Math.Min(v.Y, th - 1));
            int w = Math.Min(v.Width, tw - x), h = Math.Min(v.Height, th - y);
            if (w <= 0 || h <= 0) { w = 1; h = 1; }   // XNA 3 drew nothing into an empty viewport; one pixel is the closest FNA allows
            float min = MathHelper.Clamp(v.MinDepth, 0f, 1f), max = MathHelper.Clamp(v.MaxDepth, 0f, 1f);
            if (max < min) max = min;
            if (x == v.X && y == v.Y && w == v.Width && h == v.Height && min == v.MinDepth && max == v.MaxDepth) { device.Viewport = v; return; }
            device.Viewport = new Viewport(x, y, w, h) { MinDepth = min, MaxDepth = max };
        }

        // ---------------- Timing ----------------
        public static TimeSpan GameTime_get_ElapsedRealTime(GameTime t) { return t.ElapsedGameTime; }
        public static TimeSpan GameTime_get_TotalRealTime(GameTime t) { return t.TotalGameTime; }

        /// <summary>In XNA 4.0 a render target is itself a texture.</summary>
        public static Texture2D RenderTarget2D_GetTexture(RenderTarget2D target) { return target; }

        public static void GraphicsDevice_SetRenderTarget(GraphicsDevice device, int index, RenderTarget2D target)
        { device.SetRenderTarget(target); }

        // ---------------- Effects (XNA 3.x Begin/End -> XNA 4.0 Apply) ----------------
        public static void Effect_End(Effect effect) { }
        [ThreadStatic] static EffectPass activePass;
        public static void EffectPass_Begin(EffectPass pass) { Xna3BasicEffect.Sync(pass); pass.Apply(); activePass = pass; }
        public static void EffectPass_End(EffectPass pass) { if (activePass == pass) activePass = null; }
        /// <summary>XNA 3.x: push parameter changes made inside a pass. XNA 4.0 does this with EffectPass.Apply.</summary>
        public static void Effect_CommitChanges(Effect effect)
        {
            var pass = activePass ?? (effect.CurrentTechnique != null && effect.CurrentTechnique.Passes.Count > 0 ? effect.CurrentTechnique.Passes[0] : null);
            if (pass != null) { Xna3BasicEffect.Sync(pass); pass.Apply(); }
        }

        // ---------------- Color ----------------
        public static Color Color_get_TransparentWhite() { return new Color(255, 255, 255, 0); }
        public static Color Color_get_TransparentBlack() { return new Color(0, 0, 0, 0); }
        public static Color Color_ctor(Color rgb, byte alpha) { return new Color(rgb.R, rgb.G, rgb.B, alpha); }
        public static Color Color_ctor(Vector3 rgb, float alpha) { return new Color(new Vector4(rgb, alpha)); }

        // ---------------- Storage (XNA 3.x used the Guide and synchronous containers) ----------------
        public static IAsyncResult Guide_BeginShowStorageDeviceSelector(AsyncCallback callback, object state)
        { return StorageDevice.BeginShowSelector(callback, state); }

        public static IAsyncResult Guide_BeginShowStorageDeviceSelector(PlayerIndex player, AsyncCallback callback, object state)
        { return StorageDevice.BeginShowSelector(player, callback, state); }

        public static IAsyncResult Guide_BeginShowStorageDeviceSelector(int sizeInBytes, int directoryCount, AsyncCallback callback, object state)
        { return StorageDevice.BeginShowSelector(sizeInBytes, directoryCount, callback, state); }

        public static IAsyncResult Guide_BeginShowStorageDeviceSelector(PlayerIndex player, int sizeInBytes, int directoryCount, AsyncCallback callback, object state)
        { return StorageDevice.BeginShowSelector(player, sizeInBytes, directoryCount, callback, state); }

        public static StorageDevice Guide_EndShowStorageDeviceSelector(IAsyncResult result)
        { return StorageDevice.EndShowSelector(result); }

        public static StorageContainer StorageDevice_OpenContainer(StorageDevice device, string titleName)
        {
            IAsyncResult r = device.BeginOpenContainer(titleName, null, null);
            r.AsyncWaitHandle.WaitOne();
            return device.EndOpenContainer(r);
        }

        /// <summary>XNA 3.x exposed the container as a real folder that games used with System.IO.</summary>
        public static string StorageContainer_get_Path(StorageContainer container)
        {
            string path = null;
            foreach (FieldInfo f in typeof(StorageContainer).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (f.FieldType != typeof(string)) continue;
                string v = f.GetValue(container) as string;
                if (!string.IsNullOrEmpty(v) && System.IO.Path.IsPathRooted(v)) { path = v; if (f.Name.ToLowerInvariant().Contains("path")) break; }
            }
            if (path == null)
                path = System.IO.Path.Combine(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SavedGames"), container.DisplayName ?? "Game");
            Directory.CreateDirectory(path);
            return path;
        }

        public static string StorageContainer_get_TitleLocation()
        { return AppDomain.CurrentDomain.BaseDirectory; }


        // ---------------- Vertex streams / declarations / buffers (XNA 3.x) ----------------
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, VertexStreamCollection> vertexStreams = new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, VertexStreamCollection>();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, VertexDeclaration[]> currentDecl = new System.Runtime.CompilerServices.ConditionalWeakTable<GraphicsDevice, VertexDeclaration[]>();
        static readonly PropertyInfo vbDeclProp = typeof(VertexBuffer).GetProperty("VertexDeclaration");
        static readonly PropertyInfo vbCountProp = typeof(VertexBuffer).GetProperty("VertexCount");

        public static VertexStreamCollection GraphicsDevice_get_Vertices(GraphicsDevice device)
        { return vertexStreams.GetValue(device, d => new VertexStreamCollection(d)); }

        public static VertexStream VertexStreamCollection_get_Item(VertexStreamCollection c, int index) { return c[index]; }
        public static void VertexStream_SetSource(VertexStream s, VertexBuffer vb, int offsetInBytes, int vertexStride) { s.SetSource(vb, offsetInBytes, vertexStride); }

        public static void GraphicsDevice_set_VertexDeclaration(GraphicsDevice device, VertexDeclaration decl)
        {
            currentDecl.GetValue(device, d => new VertexDeclaration[1])[0] = decl;
            BindVertices(device);
        }
        public static VertexDeclaration GraphicsDevice_get_VertexDeclaration(GraphicsDevice device)
        { return currentDecl.GetValue(device, d => new VertexDeclaration[1])[0]; }

        /// <summary>Gives stream 0's buffer the device's current layout (XNA 4.0 keeps the layout on the buffer) and binds it.</summary>
        internal static void BindVertices(GraphicsDevice device)
        {
            var s = GraphicsDevice_get_Vertices(device)[0];
            var decl = GraphicsDevice_get_VertexDeclaration(device);
            if (s.Buffer == null) { device.SetVertexBuffer(null); return; }
            if (decl != null && decl.VertexStride > 0 && (s.Stride == 0 || s.Stride == decl.VertexStride) && !ReferenceEquals(s.Buffer.VertexDeclaration, decl))
            {
                int bytes = s.Buffer.VertexCount * s.Buffer.VertexDeclaration.VertexStride;
                vbDeclProp.SetValue(s.Buffer, decl, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, null, null);
                vbCountProp.SetValue(s.Buffer, bytes / decl.VertexStride, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance, null, null, null);
            }
            int stride = s.Buffer.VertexDeclaration.VertexStride;
            device.SetVertexBuffer(s.Buffer, stride > 0 ? s.OffsetInBytes / stride : 0);
        }

        // XNA 3.x buffers were sized in bytes with no layout; give them a 4-byte layout until a declaration is bound.
        static readonly VertexDeclaration rawLayout = new VertexDeclaration(new VertexElement(0, VertexElementFormat.Color, VertexElementUsage.Color, 0));
        public static VertexBuffer VertexBuffer_ctor(GraphicsDevice device, int sizeInBytes, BufferUsage usage)
        { return new VertexBuffer(device, rawLayout, (sizeInBytes + 3) / 4, usage); }
        public static DynamicVertexBuffer DynamicVertexBuffer_ctor(GraphicsDevice device, int sizeInBytes, BufferUsage usage)
        { return new DynamicVertexBuffer(device, rawLayout, (sizeInBytes + 3) / 4, usage); }

        public static IndexBuffer IndexBuffer_ctor(GraphicsDevice device, int sizeInBytes, BufferUsage usage, IndexElementSize elementSize)
        { return new IndexBuffer(device, elementSize, sizeInBytes / (elementSize == IndexElementSize.SixteenBits ? 2 : 4), usage); }
        public static DynamicIndexBuffer DynamicIndexBuffer_ctor(GraphicsDevice device, int sizeInBytes, BufferUsage usage, IndexElementSize elementSize)
        { return new DynamicIndexBuffer(device, elementSize, sizeInBytes / (elementSize == IndexElementSize.SixteenBits ? 2 : 4), usage); }

        public static VertexDeclaration VertexDeclaration_ctor(GraphicsDevice device, VertexElement[] elements) { return new VertexDeclaration(elements); }

        // XNA 3.x vertex types exposed their layout as a static VertexElements field and SizeInBytes.
        public static VertexElement[] VertexPositionColor_get_VertexElements() { return VertexPositionColor.VertexDeclaration.GetVertexElements(); }
        public static VertexElement[] VertexPositionTexture_get_VertexElements() { return VertexPositionTexture.VertexDeclaration.GetVertexElements(); }
        public static VertexElement[] VertexPositionColorTexture_get_VertexElements() { return VertexPositionColorTexture.VertexDeclaration.GetVertexElements(); }
        public static VertexElement[] VertexPositionNormalTexture_get_VertexElements() { return VertexPositionNormalTexture.VertexDeclaration.GetVertexElements(); }
        public static int VertexPositionColor_get_SizeInBytes() { return VertexPositionColor.VertexDeclaration.VertexStride; }
        public static int VertexPositionTexture_get_SizeInBytes() { return VertexPositionTexture.VertexDeclaration.VertexStride; }
        public static int VertexPositionColorTexture_get_SizeInBytes() { return VertexPositionColorTexture.VertexDeclaration.VertexStride; }
        public static int VertexPositionNormalTexture_get_SizeInBytes() { return VertexPositionNormalTexture.VertexDeclaration.VertexStride; }

        // ---------------- Presentation / render targets ----------------
        public static MultiSampleType PresentationParameters_get_MultiSampleType(PresentationParameters p) { return (MultiSampleType)Math.Min(16, p.MultiSampleCount); }
        public static void PresentationParameters_set_MultiSampleType(PresentationParameters p, MultiSampleType t) { p.MultiSampleCount = (int)t; }
        public static int PresentationParameters_get_MultiSampleQuality(PresentationParameters p) { return 0; }
        public static void PresentationParameters_set_MultiSampleQuality(PresentationParameters p, int q) { }
        public static bool PresentationParameters_get_EnableAutoDepthStencil(PresentationParameters p) { return p.DepthStencilFormat != DepthFormat.None; }
        public static void PresentationParameters_set_EnableAutoDepthStencil(PresentationParameters p, bool on)
        { if (!on) p.DepthStencilFormat = DepthFormat.None; else if (p.DepthStencilFormat == DepthFormat.None) p.DepthStencilFormat = DepthFormat.Depth24Stencil8; }
        public static DepthFormat PresentationParameters_get_AutoDepthStencilFormat(PresentationParameters p) { return p.DepthStencilFormat; }
        public static void PresentationParameters_set_AutoDepthStencilFormat(PresentationParameters p, DepthFormat f) { p.DepthStencilFormat = f; }

        public static RenderTarget2D RenderTarget2D_ctor(GraphicsDevice device, int width, int height, int numberLevels, SurfaceFormat format, MultiSampleType multiSampleType, int multiSampleQuality, RenderTargetUsage usage)
        { return new RenderTarget2D(device, width, height, numberLevels != 1, MapFormat((int)format), DepthFormat.Depth24Stencil8, 0, usage); }

        public static RenderTarget2D GraphicsDevice_GetRenderTarget(GraphicsDevice device, int index)
        {
            var targets = device.GetRenderTargets();
            return index < targets.Length ? targets[index].RenderTarget as RenderTarget2D : null;
        }

        // ---------------- Effects ----------------
        public static BasicEffect BasicEffect_ctor(GraphicsDevice device, EffectPool pool) { return Xna3BasicEffect.Create(device); }

        /// <summary>
        /// XNA 3.x games sometimes drive BasicEffect through its raw parameters (Parameters["World"], ["ShaderIndex"] ...)
        /// whose names and meaning differ from XNA 4.0's BasicEffect. Those lookups get stand-in parameters, and
        /// their values are copied onto the real BasicEffect's properties just before it draws.
        /// </summary>
        public static EffectParameter EffectParameterCollection_get_Item(EffectParameterCollection c, string name)
        {
            var p = Xna3BasicEffect.Lookup(c, name);
            return p ?? c[name];
        }
        public static void Effect_Begin(Effect effect) { Xna3BasicEffect.Sync(effect); }
        public static void Effect_Begin(Effect effect, SaveStateMode saveStateMode) { Xna3BasicEffect.Sync(effect); }
        public static System.Collections.Generic.IEnumerator<EffectPass> EffectPassCollection_GetEnumerator(EffectPassCollection c)
        { return ((System.Collections.Generic.IEnumerable<EffectPass>)c).GetEnumerator(); }
        public static System.Collections.Generic.IEnumerator<EffectTechnique> EffectTechniqueCollection_GetEnumerator(EffectTechniqueCollection c)
        { return ((System.Collections.Generic.IEnumerable<EffectTechnique>)c).GetEnumerator(); }

        // ---------------- Misc ----------------
        public static Color Color_ctor(Color rgb, float alpha) { return new Color(rgb.R, rgb.G, rgb.B, (byte)MathHelper.Clamp(alpha * 255f, 0f, 255f)); }
        public static string StorageContainer_get_TitleName(StorageContainer container)
        { return container.DisplayName ?? System.IO.Path.GetFileNameWithoutExtension(Assembly.GetEntryAssembly()?.Location ?? "Game"); }

        // ---------------- Events ----------------
        /// <summary>
        /// XNA 3.x component events were System.EventHandler; XNA 4.0's interfaces use EventHandler&lt;EventArgs&gt;.
        /// Bridges generated by XbligPort convert the handler. Equal target+method gives an equal delegate,
        /// so unsubscribing still works.
        /// </summary>
        public static EventHandler EventHandler_FromGeneric(EventHandler<EventArgs> h)
        {
            if (h == null) return null;
            return (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), h.Target, h.Method);
        }

        // ---------------- Gamer services ----------------
        /// <summary>XNA 3.x returned the gamer picture as a texture; there is no Xbox LIVE profile on PC.</summary>
        /// Games copy or draw it, so give a plain 64x64 placeholder picture instead of null.
        public static bool OcclusionQuery_get_IsSupported(OcclusionQuery query) { return query != null && query.IsSupportedEXT; }
        public static bool GraphicsAdapter_CheckDeviceMultiSampleType(GraphicsAdapter adapter, DeviceType deviceType, SurfaceFormat format,
            bool isFullScreen, MultiSampleType sampleType, out int qualityLevels)
        {
            qualityLevels = 1;
            return (int)sampleType <= 4;
        }
        public static bool AvatarRenderer_get_IsLoaded(AvatarRenderer renderer) { return true; }

        // XNA 3.x vertex element formats/usages were numbered differently from XNA 4.0.
        static readonly int[] elemFormat3to4 = { 0, 1, 2, 3, 4, 5, 6, 7, 4 /*Rgba32*/, 8, 9, 6 /*Rg32*/, 7 /*Rgba64*/, 4, 4, 10, 11, 0 };
        static readonly int[] elemUsage3to4 = { 0, 7, 6, 3, 10, 2, 5, 4, 12, 0, 1, 9, 8, 11 };
        public static VertexElement VertexElement_ctor(short stream, short offset, VertexElementFormat elementFormat,
            VertexElementMethod elementMethod, VertexElementUsage elementUsage, byte usageIndex)
        {
            int f = (int)elementFormat, u = (int)elementUsage;
            return new VertexElement(offset,
                (VertexElementFormat)(f >= 0 && f < elemFormat3to4.Length ? elemFormat3to4[f] : f),
                (VertexElementUsage)(u >= 0 && u < elemUsage3to4.Length ? elemUsage3to4[u] : u), usageIndex);
        }

        // ---------------- custom vertex structs ----------------
        static readonly Dictionary<Type, VertexDeclaration> vertexDecls = new Dictionary<Type, VertexDeclaration>();
        /// <summary>IVertexType.VertexDeclaration for an XNA 3.x vertex struct, built from its static VertexElement[] field.</summary>
        public static VertexDeclaration VertexDeclarationFor(Type t)
        {
            lock (vertexDecls)
            {
                VertexDeclaration d;
                if (vertexDecls.TryGetValue(t, out d)) return d;
                VertexElement[] els = null;
                const BindingFlags any = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var f in t.GetFields(any))
                    if (f.FieldType == typeof(VertexElement[])) { els = (VertexElement[])f.GetValue(null); if (els != null) break; }
                if (els == null)
                    foreach (var p in t.GetProperties(any))
                        if (p.PropertyType == typeof(VertexElement[]) && p.GetIndexParameters().Length == 0) { els = (VertexElement[])p.GetValue(null, null); if (els != null) break; }
                if (els == null) throw new ArgumentException("Vertex type " + t.FullName + " has no VertexElement[] layout.");
                d = new VertexDeclaration(System.Runtime.InteropServices.Marshal.SizeOf(t), els);
                vertexDecls[t] = d;
                return d;
            }
        }

        // ---------------- DisplayMode (struct in XNA 3.x) ----------------
        public static Xna3DisplayMode GraphicsDevice_get_DisplayMode(GraphicsDevice device) { return Xna3DisplayMode.From(device.DisplayMode); }
        public static Xna3DisplayMode GraphicsAdapter_get_CurrentDisplayMode(GraphicsAdapter adapter) { return Xna3DisplayMode.From(adapter.CurrentDisplayMode); }
        public static Xna3DisplayModeCollection GraphicsAdapter_get_SupportedDisplayModes(GraphicsAdapter adapter) { return new Xna3DisplayModeCollection(adapter.SupportedDisplayModes); }

        public static Texture2D GamerProfile_get_GamerPicture(GamerProfile profile) { return PlaceholderGamerPicture(); }

        static Texture2D gamerPicture;
        public static Texture2D PlaceholderGamerPicture()
        {
            if (gamerPicture != null && !gamerPicture.IsDisposed) return gamerPicture;
            var device = Boot.CurrentGame?.GraphicsDevice;
            if (device == null) return null;
            const int n = 64;
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = x - 31.5f, hy = y - 24f, by = y - 64f;
                    bool head = dx * dx + hy * hy < 13 * 13;
                    bool body = dx * dx + by * by < 26 * 26;
                    px[y * n + x] = head || body ? new Color(200, 210, 225) : new Color(70, 110, 60);
                }
            gamerPicture = new Texture2D(device, n, n);
            gamerPicture.SetData(px);
            return gamerPicture;
        }
    }
}
