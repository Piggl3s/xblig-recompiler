// XNA 3.x BasicEffect raw-parameter compatibility (see Xna3.EffectParameterCollection_get_Item).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace XbligCompat
{
    internal sealed class Xna3BasicEffect
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EffectParameterCollection, Xna3BasicEffect> byParams =
            new System.Runtime.CompilerServices.ConditionalWeakTable<EffectParameterCollection, Xna3BasicEffect>();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Effect, Xna3BasicEffect> byEffect =
            new System.Runtime.CompilerServices.ConditionalWeakTable<Effect, Xna3BasicEffect>();
        static readonly FieldInfo passParent = typeof(EffectPass).GetField("parentEffect", BindingFlags.NonPublic | BindingFlags.Instance);
        static ConstructorInfo paramCtor;

        // XNA 3.x BasicEffect.fx parameters: name -> (class, type, rows, cols)
        sealed class Def
        {
            public EffectParameterClass cls; public EffectParameterType type; public int rows, cols;
            public Def(EffectParameterClass c, EffectParameterType t, int r, int k) { cls = c; type = t; rows = r; cols = k; }
        }
        static readonly Dictionary<string, Def> known = new Dictionary<string, Def>
        {
            { "World", new Def(EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4) },
            { "View", new Def(EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4) },
            { "Projection", new Def(EffectParameterClass.Matrix, EffectParameterType.Single, 4, 4) },
            { "BasicTexture", new Def(EffectParameterClass.Object, EffectParameterType.Texture2D, 0, 0) },
            { "ShaderIndex", new Def(EffectParameterClass.Scalar, EffectParameterType.Int32, 1, 1) },
            { "FogEnabled", new Def(EffectParameterClass.Scalar, EffectParameterType.Single, 1, 1) },
            { "FogStart", new Def(EffectParameterClass.Scalar, EffectParameterType.Single, 1, 1) },
            { "FogEnd", new Def(EffectParameterClass.Scalar, EffectParameterType.Single, 1, 1) },
            { "FogColor", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
            { "EyePosition", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
            { "DiffuseColor", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
            { "Alpha", new Def(EffectParameterClass.Scalar, EffectParameterType.Single, 1, 1) },
            { "EmissiveColor", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
            { "SpecularColor", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
            { "SpecularPower", new Def(EffectParameterClass.Scalar, EffectParameterType.Single, 1, 1) },
            { "AmbientLightColor", new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3) },
        };
        static Xna3BasicEffect()
        {
            for (int i = 0; i < 3; i++)
                foreach (var part in new[] { "Direction", "DiffuseColor", "SpecularColor" })
                    known["DirLight" + i + part] = new Def(EffectParameterClass.Vector, EffectParameterType.Single, 1, 3);
        }

        readonly BasicEffect fx;
        readonly Dictionary<string, EffectParameter> stand = new Dictionary<string, EffectParameter>();
        Xna3BasicEffect(BasicEffect fx) { this.fx = fx; }

        public static BasicEffect Create(GraphicsDevice device)
        {
            var fx = new BasicEffect(device);
            var x = new Xna3BasicEffect(fx);
            try { byParams.Add(fx.Parameters, x); byEffect.Add(fx, x); } catch { }
            return fx;
        }

        public static EffectParameter Lookup(EffectParameterCollection c, string name)
        {
            Xna3BasicEffect x;
            if (c == null || name == null || !byParams.TryGetValue(c, out x)) return null;
            return x.Get(name);
        }

        EffectParameter Get(string name)
        {
            EffectParameter p;
            if (stand.TryGetValue(name, out p)) return p;
            Def t;
            if (!known.TryGetValue(name, out t)) return null;
            p = Make(name, t.cls, t.type, t.rows, t.cols);
            if (p == null) return null;
            Init(name, p);
            stand[name] = p;
            return p;
        }

        static EffectParameter Make(string name, EffectParameterClass cls, EffectParameterType type, int rows, int cols)
        {
            try
            {
                if (paramCtor == null)
                    foreach (var c in typeof(EffectParameter).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance))
                    {
                        var ps = c.GetParameters();
                        if (ps.Length == 12 && ps[7].ParameterType == typeof(IntPtr)) { paramCtor = c; break; }
                    }
                if (paramCtor == null) return null;
                IntPtr mem = Marshal.AllocHGlobal(64);          // kept for the life of the game; a handful per effect
                for (int i = 0; i < 64; i += 4) Marshal.WriteInt32(mem, i, 0);
                return (EffectParameter)paramCtor.Invoke(new object[] { name, "", rows, cols, 0, cls, type, IntPtr.Zero, null, mem, 64u, null });
            }
            catch { return null; }
        }

        /// <summary>Start each stand-in at the effect's current value, so unset ones change nothing.</summary>
        void Init(string name, EffectParameter p)
        {
            switch (name)
            {
                case "World": p.SetValue(fx.World); break;
                case "View": p.SetValue(fx.View); break;
                case "Projection": p.SetValue(fx.Projection); break;
                case "BasicTexture": p.SetValue(fx.Texture); break;
                case "ShaderIndex":
                    p.SetValue((fx.VertexColorEnabled ? 1 : 0) | (fx.TextureEnabled ? 2 : 0) | (fx.LightingEnabled ? (fx.PreferPerPixelLighting ? 8 : 4) : 0));
                    break;
                case "FogEnabled": p.SetValue(fx.FogEnabled ? 1f : 0f); break;
                case "FogStart": p.SetValue(fx.FogStart); break;
                case "FogEnd": p.SetValue(fx.FogEnd); break;
                case "FogColor": p.SetValue(fx.FogColor); break;
                case "EyePosition": break;
                case "DiffuseColor": p.SetValue(fx.DiffuseColor); break;
                case "Alpha": p.SetValue(fx.Alpha); break;
                case "EmissiveColor": p.SetValue(fx.EmissiveColor); break;
                case "SpecularColor": p.SetValue(fx.SpecularColor); break;
                case "SpecularPower": p.SetValue(fx.SpecularPower); break;
                case "AmbientLightColor": p.SetValue(fx.AmbientLightColor); break;
                default:
                    var l = Light(name[8] - '0');
                    string part = name.Substring(9);
                    p.SetValue(part == "Direction" ? l.Direction : part == "DiffuseColor" ? l.DiffuseColor : l.SpecularColor);
                    break;
            }
        }

        DirectionalLight Light(int i) => i == 0 ? fx.DirectionalLight0 : i == 1 ? fx.DirectionalLight1 : fx.DirectionalLight2;

        public static void Sync(EffectPass pass)
        {
            if (pass == null || passParent == null) return;
            Sync(passParent.GetValue(pass) as Effect);
        }

        public static void Sync(Effect effect)
        {
            Xna3BasicEffect x;
            if (effect == null || !byEffect.TryGetValue(effect, out x) || x.stand.Count == 0) return;
            try { x.Apply(); } catch { }
        }

        void Apply()
        {
            foreach (var kv in stand)
            {
                var p = kv.Value;
                switch (kv.Key)
                {
                    case "World": fx.World = p.GetValueMatrix(); break;
                    case "View": fx.View = p.GetValueMatrix(); break;
                    case "Projection": fx.Projection = p.GetValueMatrix(); break;
                    case "BasicTexture": fx.Texture = p.GetValueTexture2D(); break;
                    case "ShaderIndex":
                        {
                            // XNA 3 BasicEffect: +1 vertex colour, +2 texture, 4-7 vertex lighting, 8-11 per-pixel lighting
                            int i = p.GetValueInt32();
                            fx.VertexColorEnabled = (i & 1) != 0;
                            fx.TextureEnabled = (i & 2) != 0;
                            fx.LightingEnabled = i >= 4;
                            fx.PreferPerPixelLighting = i >= 8;
                            if (fx.LightingEnabled)
                            { fx.DirectionalLight0.Enabled = true; fx.DirectionalLight1.Enabled = true; fx.DirectionalLight2.Enabled = true; }
                            break;
                        }
                    case "FogEnabled": fx.FogEnabled = p.GetValueSingle() != 0f; break;
                    case "FogStart": fx.FogStart = p.GetValueSingle(); break;
                    case "FogEnd": fx.FogEnd = p.GetValueSingle(); break;
                    case "FogColor": fx.FogColor = p.GetValueVector3(); break;
                    case "EyePosition": break;   // XNA 4.0 derives it from View
                    case "DiffuseColor": fx.DiffuseColor = p.GetValueVector3(); break;
                    case "Alpha": fx.Alpha = p.GetValueSingle(); break;
                    case "EmissiveColor": fx.EmissiveColor = p.GetValueVector3(); break;
                    case "SpecularColor": fx.SpecularColor = p.GetValueVector3(); break;
                    case "SpecularPower": fx.SpecularPower = p.GetValueSingle(); break;
                    case "AmbientLightColor": fx.AmbientLightColor = p.GetValueVector3(); break;
                    default:
                        {
                            var l = Light(kv.Key[8] - '0');
                            string part = kv.Key.Substring(9);
                            if (part == "Direction") l.Direction = p.GetValueVector3();
                            else if (part == "DiffuseColor") l.DiffuseColor = p.GetValueVector3();
                            else l.SpecularColor = p.GetValueVector3();
                            break;
                        }
                }
            }
        }
    }
}
