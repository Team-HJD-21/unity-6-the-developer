using System;
using System.Collections.Generic;
using TeamHJD.Game.Content;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    internal sealed class FieldTurretStatusFx
    {
        private const float PixelsPerUnit = 10f;
        private const int SmokeLimit = 4;
        private const int FireCount = 2;
        private const float PartHeatRisePerSecond = 2f;
        private const int GlowOrderOffset = 5;
        private static readonly string[] SmokeNames =
        {
            "Turret Status Smoke", "Turret Status Smoke 2", "Turret Status Smoke 3", "Turret Status Smoke 4"
        };
        private static readonly string[] FireNames = { "Turret Status Flame", "Turret Status Flame 2" };
        private static readonly int AtlasTextureId = Shader.PropertyToID("_LedTexture");
        private static readonly int EmissionTextureId = Shader.PropertyToID("_EmissionTex");
        private static Atlas _sharedAtlas;

        private struct SmokeSource
        {
            public SpriteRenderer Renderer;
            public Vector3 Origin;
            public double StartedAt;
            public int WreckFrame;
        }

        private readonly Atlas _atlas;
        private readonly SpriteRenderer _gun;
        private SpriteRenderer _heatGlowRenderer;
        private float _displayedPartHeat;
        private double? _partHeatUpdatedAt;
        private readonly System.Random _visualRandom;
        private readonly SmokeSource[] _smoke = new SmokeSource[SmokeLimit];
        private readonly SpriteRenderer[] _fire = new SpriteRenderer[FireCount];
        private readonly Vector3[] _fireOrigins = new Vector3[FireCount];
        private int _smokeCount;
        private double _wreckStartedAt;
        private double _recoveryStartedAt;
        private bool _wasDestroyed;
        private bool _recovering;

        public SpriteRenderer HeatGlowRenderer { get; private set; }
        public float HeatGlowStrength => _displayedPartHeat;

        private FieldTurretStatusFx(Atlas atlas, SpriteRenderer gun)
        {
            _atlas = atlas;
            _gun = gun;
            _visualRandom = new System.Random(gun.GetInstanceID());
        }

        internal static Atlas GetSharedAtlas() => _sharedAtlas ??= Atlas.Load();

        public static FieldTurretStatusFx Create(SpriteRenderer gun)
        {
            var atlas = GetSharedAtlas();
            return atlas == null ? null : new FieldTurretStatusFx(atlas, gun);
        }

        public void Update(double now, bool destroyed, int damagedSmokeCount, float heatRatio)
        {
            HeatGlowRenderer = null;
            if (destroyed)
            {
                Hide(_heatGlowRenderer);
                _displayedPartHeat = 0f;
                _partHeatUpdatedAt = null;
                UpdateWreck(now);
                return;
            }

            if (_wasDestroyed)
            {
                _wasDestroyed = false;
                _recovering = true;
                _recoveryStartedAt = now;
            }
            UpdateGlow(now, heatRatio);

            if (_recovering)
            {
                int frame = _atlas.GetFrameIndex(_atlas.Recovery[0], now - _recoveryStartedAt);
                if (frame >= 0)
                {
                    for (int i = 0; i < _smokeCount; i++)
                    {
                        var clip = _atlas.Recovery[_smoke[i].WreckFrame];
                        double durationScale = 1d - .17d * i;
                        DrawSmoke(i, clip, _atlas.GetFrameIndex(clip, (now - _recoveryStartedAt) / durationScale));
                    }
                    return;
                }

                _recovering = false;
            }

            SetSmokeCount(damagedSmokeCount, now);
            for (int i = 0; i < _smokeCount; i++)
                DrawSmoke(i, _atlas.Damaged, _atlas.GetFrameIndex(_atlas.Damaged, now - _smoke[i].StartedAt));
        }

        private void UpdateWreck(double now)
        {
            if (!_wasDestroyed)
            {
                _wasDestroyed = true;
                _recovering = false;
                _wreckStartedAt = now;
                SetSmokeCount(SmokeLimit, now);
            }

            double elapsed = now - _wreckStartedAt;
            for (int i = 0; i < _smokeCount; i++)
            {
                int frame = _atlas.GetFrameIndex(_atlas.WreckSmoke, elapsed + 5d * i / _atlas.Fps);
                _smoke[i].WreckFrame = Mathf.Max(0, frame);
                DrawSmoke(i, _atlas.WreckSmoke, frame);
            }
            for (int i = 0; i < FireCount; i++)
            {
                int frame = _atlas.GetFrameIndex(_atlas.WreckFlame, elapsed + 7d * i / _atlas.Fps);
                Draw(ref _fire[i], FireNames[i], _atlas.WreckFlame, frame, 3, _fireOrigins[i], .85f);
            }
        }

        private void UpdateGlow(double now, float heatRatio)
        {
            float rise = _partHeatUpdatedAt.HasValue
                ? (float)Math.Max(0d, now - _partHeatUpdatedAt.Value) * PartHeatRisePerSecond
                : 1f;
            _displayedPartHeat = Mathf.Min(heatRatio, _displayedPartHeat + rise);
            _partHeatUpdatedAt = now;

            Sprite sprite = _gun.sprite;
            if (_displayedPartHeat <= 0f || sprite == null || !_gun.enabled || _gun.forceRenderingOff)
            {
                Hide(_heatGlowRenderer);
                return;
            }

            DrawSprite(ref _heatGlowRenderer, "Turret Overheat", sprite, _atlas.GetHeatMaterial(sprite),
                GlowOrderOffset, Vector3.zero, 1f, _displayedPartHeat, mirrorSprite: true);
            HeatGlowRenderer = _heatGlowRenderer;
        }

        private void SetSmokeCount(int count, double now)
        {
            if (_smokeCount == count) return;
            if (_smokeCount == 0) PickOrigins();

            for (int i = _smokeCount; i < count; i++)
                _smoke[i].StartedAt = now;
            for (int i = count; i < _smokeCount; i++)
                Hide(_smoke[i].Renderer);
            _smokeCount = count;
        }

        private void PickOrigins()
        {
            // Six non-overlapping cells inside the opaque area shared by Stage1 gun sprites.
            int[] cells = { 0, 1, 2, 3, 4, 5 };
            float pixelsPerUnit = _gun.sprite != null ? _gun.sprite.pixelsPerUnit : PixelsPerUnit;
            for (int i = 0; i < cells.Length; i++)
            {
                int pick = _visualRandom.Next(i, cells.Length);
                int cell = cells[pick];
                cells[pick] = cells[i];

                float x = ((cell % 3 - 1) * 9 + _visualRandom.Next(-2, 3)) / pixelsPerUnit;
                float y = ((cell < 3 ? -8 : 8) + _visualRandom.Next(-2, 3)) / pixelsPerUnit;
                var origin = new Vector3(x, y, 0f);
                if (i < SmokeLimit) _smoke[i].Origin = origin;
                else _fireOrigins[i - SmokeLimit] = origin;
            }
        }

        private void DrawSmoke(int index, Clip clip, int frame)
        {
            ref SmokeSource source = ref _smoke[index];
            Draw(ref source.Renderer, SmokeNames[index], clip, frame, 2, source.Origin, .72f);
        }

        private static void Hide(SpriteRenderer renderer)
        {
            if (renderer != null && renderer.enabled) renderer.enabled = false;
        }

        public void HideFire()
        {
            foreach (var renderer in _fire) Hide(renderer);
        }

        public void Reset()
        {
            SetSmokeCount(0, 0d);
            HideFire();
            Hide(_heatGlowRenderer);
            HeatGlowRenderer = null;
            _displayedPartHeat = 0f;
            _partHeatUpdatedAt = null;
            _wasDestroyed = false;
            _recovering = false;
        }

        public void RebaseTime(double offset)
        {
            for (int i = 0; i < _smokeCount; i++)
                _smoke[i].StartedAt += offset;
            _wreckStartedAt += offset;
            _recoveryStartedAt += offset;
            _partHeatUpdatedAt += offset;
        }

        public void Encapsulate(ref Bounds bounds)
        {
            for (int i = 0; i < _smokeCount; i++)
            {
                var renderer = _smoke[i].Renderer;
                if (renderer != null && renderer.enabled) bounds.Encapsulate(renderer.bounds);
            }
            foreach (var renderer in _fire)
                if (renderer != null && renderer.enabled) bounds.Encapsulate(renderer.bounds);
            if (_heatGlowRenderer != null && _heatGlowRenderer.enabled) bounds.Encapsulate(_heatGlowRenderer.bounds);
        }

        public void ApplyGunMask()
        {
            for (int i = 0; i < _smokeCount; i++)
                SetMask(_smoke[i].Renderer);
            foreach (var renderer in _fire) SetMask(renderer);
            SetMask(_heatGlowRenderer);
        }

        private void SetMask(SpriteRenderer renderer)
        {
            if (renderer != null && renderer.maskInteraction != _gun.maskInteraction)
                renderer.maskInteraction = _gun.maskInteraction;
        }

        private void Draw(ref SpriteRenderer renderer, string name, Clip clip, int frame, int orderOffset,
            Vector3 origin, float scale)
        {
            if (frame < 0)
            {
                Hide(renderer);
                return;
            }

            DrawSprite(ref renderer, name, _atlas.GetSprite(clip.from + frame), _atlas.Material,
                orderOffset, origin, scale);
        }

        private void DrawSprite(ref SpriteRenderer renderer, string name, Sprite sprite, Material material,
            int orderOffset, Vector3 origin, float scale, float opacity = 1f, bool mirrorSprite = false)
        {
            if (renderer == null)
            {
                var obj = new GameObject(name) { layer = _gun.gameObject.layer };
                obj.transform.SetParent(_gun.transform, false); // The gun's SortingGroup owns the tree masks.
                renderer = obj.AddComponent<SpriteRenderer>();
            }

            if (renderer.sharedMaterial != material) renderer.sharedMaterial = material;

            origin.x *= _gun.flipX ? -1f : 1f;
            origin.y *= _gun.flipY ? -1f : 1f;
            renderer.transform.localPosition = origin;
            renderer.transform.localScale = new Vector3(scale, scale, 1f);

            renderer.flipX = mirrorSprite && _gun.flipX;
            renderer.flipY = mirrorSprite && _gun.flipY;
            renderer.color = new Color(1f, 1f, 1f, opacity);
            if (renderer.sprite != sprite) renderer.sprite = sprite;
            renderer.sortingLayerID = _gun.sortingLayerID;
            renderer.sortingOrder = _gun.sortingOrder + orderOffset;
            renderer.enabled = true;
        }

        internal sealed class Atlas
        {
            private readonly AtlasData _data;
            private readonly Texture2D _texture;
            private readonly Sprite[] _sprites;

            private readonly Shader _emissionShader;
            private readonly Dictionary<Sprite, Material> _heatMaterials = new();
            private static readonly int EmissionUvRectId = Shader.PropertyToID("_EmissionUvRect");

            public readonly Material Material;
            public readonly Clip Damaged;
            public readonly Clip WreckSmoke;
            public readonly Clip WreckFlame;
            public readonly Clip[] Recovery;
            public int Fps => _data.meta.pixelfx.fps;

            private Atlas(AtlasData data, Texture2D texture, Shader shader, Dictionary<string, Clip> clips,
                Shader emissionShader)
            {
                _data = data;
                _texture = texture;
                _sprites = new Sprite[data.frames.Length];
                Damaged = clips["damaged"];
                WreckSmoke = clips["wreckSmoke"];
                WreckFlame = clips["wreckFlame"];
                Recovery = new Clip[WreckSmoke.Count];
                for (int index = 0; index < Recovery.Length; index++)
                    Recovery[index] = clips["recovery" + index];

                Material = new Material(shader) { name = "Turret Status Sprite Atlas", hideFlags = HideFlags.DontSave };
                Material.SetTexture(AtlasTextureId, texture); // Use the same mask-safe texture binding as the LED.
                _emissionShader = emissionShader;
            }

            public static Atlas Load()
            {
                var texture = Resources.Load<Texture2D>("FieldTurretStatusFx");
                var frames = Resources.Load<TextAsset>("FieldTurretStatusFxFrames");
                var shader = Resources.Load<Shader>("FieldTurretLed");
                var emissionShader = Resources.Load<Shader>("FieldTurretHeatEmission");
                if (texture == null || frames == null || shader == null || emissionShader == null)
                {
                    Debug.LogError("Field turret status VFX resources are missing.");
                    return null;
                }

                var data = JsonUtility.FromJson<AtlasData>(frames.text);
                var clips = new Dictionary<string, Clip>(StringComparer.Ordinal);
                foreach (Clip clip in data.meta.frameTags) clips.Add(clip.name, clip);
                return new Atlas(data, texture, shader, clips, emissionShader);
            }

            public Material GetHeatMaterial(Sprite sprite)
            {
                if (_heatMaterials.TryGetValue(sprite, out var material))
                    return material;

                Vector2 min = Vector2.one, max = Vector2.zero;
                foreach (Vector2 uv in sprite.uv)
                {
                    min = Vector2.Min(min, uv);
                    max = Vector2.Max(max, uv);
                }

                material = new Material(_emissionShader) { name = "Turret Heat " + sprite.name, hideFlags = HideFlags.DontSave };
                material.SetTexture(EmissionTextureId, sprite.texture);
                material.SetVector(EmissionUvRectId, new Vector4(min.x, min.y, max.x, max.y));
                _heatMaterials.Add(sprite, material);
                return material;
            }

            public int GetFrameIndex(Clip clip, double elapsed)
            {
                if (elapsed < 0 || double.IsInfinity(elapsed)) return -1;
                double frame = Math.Floor(elapsed * Fps);
                if (clip.loop) return (int)(frame % clip.Count);
                return frame < clip.Count ? (int)frame : -1;
            }

            public Sprite GetSprite(int index)
            {
                if (_sprites[index] != null) return _sprites[index];
                Frame frame = _data.frames[index];
                FrameRect rect = frame.frame;
                int[] pivot = _data.meta.pixelfx.pivot;
                var sprite = Sprite.Create(_texture, new Rect(rect.x, _texture.height - rect.y - rect.h, rect.w, rect.h),
                    new Vector2((float)pivot[0] / rect.w, 1f - (float)pivot[1] / rect.h),
                    PixelsPerUnit, 0, SpriteMeshType.FullRect);
                sprite.name = frame.filename;
                sprite.hideFlags = HideFlags.DontSave;
                _sprites[index] = sprite;
                return sprite;
            }
        }

        [Serializable] private sealed class AtlasData { public Frame[] frames; public AtlasMeta meta; }
        [Serializable] private sealed class AtlasMeta { public Clip[] frameTags; public PixelFx pixelfx; }
        [Serializable] private sealed class PixelFx { public int fps; public int[] pivot; }
        [Serializable] private sealed class Frame { public string filename; public FrameRect frame; }
        [Serializable] private struct FrameRect { public int x, y, w, h; }
        [Serializable] internal sealed class Clip
        {
            public string name;
            public int from, to;
            public bool loop;
            public int Count => to - from + 1;
        }
    }
}
