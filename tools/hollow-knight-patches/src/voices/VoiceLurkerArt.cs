#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Pale Lurker with the flower: two pictures that the launcher takes from Hallownest Vocalized's main file,
    /// each with its frames in a row. Frames, speeds and anchor come from its PaleFlower
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    internal sealed class VoiceLurkerArt
    {
        const string IdleFile = "Pale_Lurker_Flower_Idle.png", SnatchFile = "Pale_Lurker_Flower_Snatch.png";
        const float PixelsPerMetre = 66f;

        static readonly Vector2 Anchor = new Vector2(139f, 128f);
        static readonly int[] IdleFrames = { 0, 1, 2, 3, 4, 5 };
        static readonly int[] SnatchFrames = { 0, 0, 0, 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 4, 4, 4, 4 };

        GameObject _holder;
        Texture2D _idle, _snatch;
        Material _idleMaterial, _snatchMaterial;

        public tk2dSpriteAnimationClip Idle { get; private set; }
        public tk2dSpriteAnimationClip Snatch { get; private set; }

        static string PathOf(string file)
        {
            return Path.Combine(Path.Combine(Path.Combine(Application.persistentDataPath, "voices"), "extras"), file);
        }

        /// <summary>Null when both pictures are there.</summary>
        public static string Missing()
        {
            foreach (string file in new[] { IdleFile, SnatchFile })
                if (!File.Exists(PathOf(file))) return "no " + file;
            return null;
        }

        /// <summary>Null, and the reason in the log, when they cannot be used.</summary>
        public static VoiceLurkerArt Load(GameObject lurker)
        {
            var art = new VoiceLurkerArt();
            try
            {
                var sprite = lurker.GetComponent<tk2dSprite>();
                // Of its own sprites, for the shader the game draws it with.
                Material material = sprite.Collection.FirstValidDefinition.material;
                art._holder = new GameObject("__VoiceLurkerArt__");
                UnityEngine.Object.DontDestroyOnLoad(art._holder);
                art._idle = Picture(IdleFile);
                art._snatch = Picture(SnatchFile);
                art._idleMaterial = new Material(material) { mainTexture = art._idle };
                art._snatchMaterial = new Material(material) { mainTexture = art._snatch };
                art.Idle = Clip("IdleFlower", 12f, tk2dSpriteAnimationClip.WrapMode.Loop, IdleFrames,
                    art.Collection(art._idleMaterial, 6));
                art.Snatch = Clip("SnatchFlower", 60f, tk2dSpriteAnimationClip.WrapMode.Once, SnatchFrames,
                    art.Collection(art._snatchMaterial, 5));
                return art;
            }
            catch (Exception e)
            {
                Debug.LogError("[HK voices] Pale Lurker's pictures: " + e);
                art.Unload();
                return null;
            }
        }

        public void Unload()
        {
            foreach (UnityEngine.Object thing in new UnityEngine.Object[] { _holder, _idle, _snatch, _idleMaterial, _snatchMaterial })
                if (thing != null) UnityEngine.Object.Destroy(thing);
        }

        static Texture2D Picture(string file)
        {
            var picture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(picture, File.ReadAllBytes(PathOf(file)), true))
            {
                UnityEngine.Object.Destroy(picture);
                throw new InvalidDataException(file);
            }
            picture.wrapMode = TextureWrapMode.Clamp;
            return picture;
        }

        static tk2dSpriteAnimationClip Clip(
            string name, float fps, tk2dSpriteAnimationClip.WrapMode wrap, int[] frames, tk2dSpriteCollectionData sprites)
        {
            var clip = new tk2dSpriteAnimationClip
            {
                name = name, fps = fps, wrapMode = wrap, frames = new tk2dSpriteAnimationFrame[frames.Length],
            };
            for (int i = 0; i < frames.Length; i++)
                clip.frames[i] = new tk2dSpriteAnimationFrame { spriteCollection = sprites, spriteId = frames[i] };
            return clip;
        }

        // tk2d can build this itself, but asks for a shader by its name, which a build may not have.
        tk2dSpriteCollectionData Collection(Material material, int count)
        {
            var sprites = _holder.AddComponent<tk2dSpriteCollectionData>();
            sprites.Transient = true;
            sprites.version = tk2dSpriteCollectionData.CURRENT_VERSION;
            sprites.material = material;
            sprites.materials = new[] { material };
            sprites.textures = new[] { material.mainTexture };
            sprites.spriteDefinitions = new tk2dSpriteDefinition[count];
            float width = material.mainTexture.width / (float)count, height = material.mainTexture.height;
            for (int i = 0; i < count; i++)
                sprites.spriteDefinitions[i] = Frame(i, count, width, height, material);
            return sprites;
        }

        static tk2dSpriteDefinition Frame(int index, int count, float width, float height, Material material)
        {
            const float scale = 1f / PixelsPerMetre;
            // The anchor counts from the upper left corner of the frame.
            float left = -Anchor.x * scale, right = (width - Anchor.x) * scale;
            float top = Anchor.y * scale, bottom = (Anchor.y - height) * scale;
            float u0 = index / (float)count, u1 = (index + 1) / (float)count;
            var bounds = new[]
            {
                new Vector3((left + right) / 2f, (top + bottom) / 2f, 0f), new Vector3(right - left, top - bottom, 0f),
            };
            return new tk2dSpriteDefinition
            {
                name = index.ToString(),
                material = material,
                positions = new[]
                {
                    new Vector3(left, bottom, 0f), new Vector3(right, bottom, 0f),
                    new Vector3(left, top, 0f), new Vector3(right, top, 0f),
                },
                uvs = new[] { new Vector2(u0, 0f), new Vector2(u1, 0f), new Vector2(u0, 1f), new Vector2(u1, 1f) },
                normals = new Vector3[0],
                tangents = new Vector4[0],
                indices = new[] { 0, 3, 1, 2, 3, 0 },
                boundsData = bounds,
                untrimmedBoundsData = bounds,
                texelSize = new Vector2(scale, scale),
            };
        }
    }
}
#endif
