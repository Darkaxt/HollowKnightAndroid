using System;
using System.IO;
using System.Text;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public sealed class VoiceSaveDataTests : IDisposable
    {
        readonly string _root;

        public VoiceSaveDataTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "dualsouls-voice-save-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        public void Dispose()
        {
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
            catch { }
        }

        static string HashOf(string text)
        {
            return VoiceSaveData.HashBytes(Encoding.UTF8.GetBytes(text));
        }

        [Fact]
        public void GetSet_DoesNotWritePerLineAndWritesOnlyWhenVoicesOn()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("save-slot-1");
            store.LoadForSlot(1, hash);
            store.Set("heard:ELDERBUG_0", "1");

            Assert.False(File.Exists(store.SlotPath(1)));
            Assert.False(store.Flush(hash, false));
            Assert.False(File.Exists(store.SlotPath(1)));

            Assert.True(store.Flush(hash, true));
            Assert.True(File.Exists(store.SlotPath(1)));

            var reloaded = new VoiceSaveData(_root);
            Assert.True(reloaded.LoadForSlot(1, hash));
            Assert.Equal("1", reloaded.Get("heard:ELDERBUG_0"));
        }

        [Fact]
        public void ForeignSave_InSameSlotIsIgnored()
        {
            var store = new VoiceSaveData(_root);
            string originalHash = HashOf("original-save");
            string foreignHash = HashOf("downloaded-different-save");

            store.LoadForSlot(1, originalHash);
            store.Set("enemy:Crossroads_01:Crawlid", "2");
            Assert.True(store.Flush(originalHash, true));

            var foreign = new VoiceSaveData(_root);
            Assert.False(foreign.LoadForSlot(1, foreignHash));
            Assert.Null(foreign.Get("enemy:Crossroads_01:Crawlid"));
        }

        [Fact]
        public void CopyAndClearSlot_FollowSlotLifecycle()
        {
            var store = new VoiceSaveData(_root);
            string hash1 = HashOf("slot-1");
            string hash2 = HashOf("slot-2");

            store.LoadForSlot(1, hash1);
            store.Set("lurker:spared", "1");
            Assert.True(store.Flush(hash1, true));

            store.CopySlot(1, 2, hash2);
            var slot2 = new VoiceSaveData(_root);
            Assert.True(slot2.LoadForSlot(2, hash2));
            Assert.Equal("1", slot2.Get("lurker:spared"));

            store.ClearSlot(1);
            Assert.False(File.Exists(store.SlotPath(1)));
            Assert.Null(store.Get("lurker:spared"));
        }

        [Fact]
        public void SaveState_CopiesAndRestoresData()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("slot-1-state");
            store.LoadForSlot(1, hash);
            store.Set("grub:abyss19", "4");
            store.SaveState(1, 3, true);

            store.Set("grub:abyss19", "7");
            Assert.Equal("7", store.Get("grub:abyss19"));

            Assert.True(store.LoadState(1, 3, hash));
            Assert.Equal("4", store.Get("grub:abyss19"));
        }

        [Fact]
        public void DamagedFile_CountsAsEmptyAndIsKeptAside()
        {
            var store = new VoiceSaveData(_root);
            string path = store.SlotPath(1);
            File.WriteAllText(path, "not-a-valid-header\ncorrupt-line\n", Encoding.UTF8);

            Assert.False(store.LoadForSlot(1, HashOf("slot-1")));
            Assert.False(File.Exists(path));
            Assert.True(File.Exists(path + ".corrupt"));
        }

        [Fact]
        public void InterruptedWrite_LeavesExistingFileIntactAndIgnoresStrayTemp()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("slot-1");
            store.LoadForSlot(1, hash);
            store.Set("heard:A", "1");
            Assert.True(store.Flush(hash, true));

            File.WriteAllText(store.SlotPath(1) + ".tmp", "partial-write", Encoding.UTF8);

            var reloaded = new VoiceSaveData(_root);
            Assert.True(reloaded.LoadForSlot(1, hash));
            Assert.Equal("1", reloaded.Get("heard:A"));
        }
    }
}
