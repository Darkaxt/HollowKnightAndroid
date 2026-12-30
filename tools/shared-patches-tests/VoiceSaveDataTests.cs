using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using DualSouls.Saves;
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
            SaveMarks.SlotCleared = null;
            SaveMarks.SaveWritten = null;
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
        public void KilledBetweenOurWriteAndGameSave_PreviousHashStillLoads()
        {
            var store = new VoiceSaveData(_root);
            string oldHash = HashOf("save-v1");
            string newHash = HashOf("save-v2");

            store.LoadForSlot(1, oldHash);
            store.Set("enemy:Town:Elderbug", "3");
            Assert.True(store.OnBeforeSaveWritten(1, newHash, oldHash, true));

            // App was killed before user1.dat was overwritten, so disk still has oldHash.
            var afterCrash = new VoiceSaveData(_root);
            Assert.True(afterCrash.LoadForSlot(1, oldHash));
            Assert.Equal("3", afterCrash.Get("enemy:Town:Elderbug"));

            // If user1.dat did finish writing, newHash also loads cleanly.
            var afterSuccess = new VoiceSaveData(_root);
            Assert.True(afterSuccess.LoadForSlot(1, newHash));
            Assert.Equal("3", afterSuccess.Get("enemy:Town:Elderbug"));
        }

        [Fact]
        public void VoicesOffInBetween_RefreshesHashesWithoutLosingDataOrCreatingNewFiles()
        {
            var store = new VoiceSaveData(_root);
            string hash1 = HashOf("save-v1");
            string hash2 = HashOf("save-v2");
            string foreignHash = HashOf("foreign-save");

            // Slot 1 has voice data from an earlier session.
            store.LoadForSlot(1, hash1);
            store.Set("lurker:spared", "1");
            Assert.True(store.OnBeforeSaveWritten(1, hash1, null, true));

            // Player plays a session with voices off and saves (hash1 -> hash2).
            Assert.True(store.OnBeforeSaveWritten(1, hash2, hash1, false));
            var reloaded = new VoiceSaveData(_root);
            Assert.True(reloaded.LoadForSlot(1, hash2));
            Assert.Equal("1", reloaded.Get("lurker:spared"));

            // Slot 2 has no store file: voices off must not create one.
            Assert.False(store.OnBeforeSaveWritten(2, hash2, hash1, false));
            Assert.False(File.Exists(store.SlotPath(2)));

            // Foreign save written while voices are off must not inherit slot 1's store.
            Assert.False(store.OnBeforeSaveWritten(1, HashOf("foreign-v2"), foreignHash, false));
        }

        [Fact]
        public void AsyncWrites_AreSerializedAndNewestContentWins()
        {
            var store = new VoiceSaveData(_root);
            string hash1 = HashOf("v1");
            string hash2 = HashOf("v2");
            string hash3 = HashOf("v3");
            store.LoadForSlot(1, hash1);

            var enteredFirst = new ManualResetEventSlim(false);
            var releaseFirst = new ManualResetEventSlim(false);
            int concurrent = 0;
            int maxConcurrent = 0;
            var writtenContents = new List<string>();

            store.WriteOverride = (path, content) =>
            {
                int now = Interlocked.Increment(ref concurrent);
                if (now > maxConcurrent) maxConcurrent = now;
                if (writtenContents.Count == 0)
                {
                    enteredFirst.Set();
                    releaseFirst.Wait(TimeSpan.FromSeconds(5));
                }
                writtenContents.Add(content);
                File.WriteAllText(path, content, new UTF8Encoding(false));
                Interlocked.Decrement(ref concurrent);
            };

            store.Set("k", "first");
            store.FlushAsync(hash1, true);
            Assert.True(enteredFirst.Wait(TimeSpan.FromSeconds(5)));

            // Queue two newer snapshots while the first write is still in progress.
            store.Set("k", "second");
            store.FlushAsync(hash2, true);
            store.Set("k", "third");
            store.FlushAsync(hash3, true);

            releaseFirst.Set();
            store.DrainPendingWrites();

            Assert.Equal(1, maxConcurrent);
            var reloaded = new VoiceSaveData(_root);
            Assert.True(reloaded.LoadForSlot(1, hash3));
            Assert.Equal("third", reloaded.Get("k"));
        }

        [Fact]
        public void FailedWrite_KeepsDirtyAndReportsOncePerSession()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("slot-1");
            store.LoadForSlot(1, hash);
            store.Set("heard:A", "1");

            var errors = new List<string>();
            store.Problem = errors.Add;
            store.WriteOverride = (p, c) => { throw new IOException("disk full"); };

            Assert.False(store.Flush(hash, true));
            Assert.True(store.IsDirty);
            Assert.Single(errors);

            // Second failure still keeps dirty and does not spam Problem.
            Assert.False(store.Flush(hash, true));
            Assert.True(store.IsDirty);
            Assert.Single(errors);

            // Succeeding later clears dirty.
            store.WriteOverride = null;
            Assert.True(store.Flush(hash, true));
            Assert.False(store.IsDirty);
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
        public void SaveState_RefusesOtherProfileAndClearsWhenMadeWithVoicesOff()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("slot-1-state");
            store.LoadForSlot(1, hash);
            store.Set("grub:abyss19", "4");
            store.SaveState(1, 3, true);

            // Copy profile 1's state file into profile 2's path -> LoadState for profile 2 must refuse it.
            File.Copy(store.StatePath(1, 3), store.StatePath(2, 3), true);
            Assert.False(store.LoadState(2, 3, hash));
            Assert.Null(store.Get("grub:abyss19"));

            // Normal restore for profile 1 works.
            Assert.True(store.LoadState(1, 3, hash));
            Assert.Equal("4", store.Get("grub:abyss19"));

            // A save state made before voices were on (or with voices off) leaves an empty store, not previous values.
            store.SaveState(1, 3, false);
            Assert.False(store.LoadState(1, 3, hash));
            Assert.Null(store.Get("grub:abyss19"));
        }

        [Fact]
        public void DeleteState_RemovesOnlyThatProfilesState()
        {
            var store = new VoiceSaveData(_root);
            string hash = HashOf("slot-1-state");
            store.LoadForSlot(1, hash);
            store.Set("grub:abyss19", "4");
            Assert.True(store.Flush(hash, true));
            store.SaveState(1, 3, true);
            store.SaveState(1, 4, true);
            File.Copy(store.StatePath(1, 3), store.StatePath(2, 3), true);

            store.DeleteState(1, 3);

            Assert.False(File.Exists(store.StatePath(1, 3)));
            Assert.True(File.Exists(store.StatePath(1, 4)));
            Assert.True(File.Exists(store.StatePath(2, 3)));
            Assert.True(File.Exists(store.SlotPath(1)));
            Assert.Equal("4", store.Get("grub:abyss19"));
            store.DeleteState(1, 3);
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

        [Fact]
        public void SaveMarks_SlotClearedRunsAllSubscribersEvenIfFirstThrows()
        {
            string marksFile = Path.Combine(_root, "marks.txt");
            SaveMarks.Configure(marksFile, () => 1, slot => Path.Combine(_root, "user" + slot + ".dat"));

            bool secondRan = false;
            SaveMarks.SlotCleared = slot => { throw new InvalidOperationException("boom"); };
            SaveMarks.SlotCleared += slot => { if (slot == 1) secondRan = true; };

            SaveMarks.BeforeClear(1);
            Assert.True(secondRan);
        }

        [Fact]
        public void MissingSave_WithExistingStore_CountsAsNoMatchWhileSidecarStillLoads()
        {
            var store = new VoiceSaveData(_root);
            string oldHash = HashOf("old-save");
            string newHash = HashOf("new-save");

            store.LoadForSlot(1, oldHash);
            store.Set("heard:A", "1");
            Assert.True(store.Flush(oldHash, true));
            store.SaveState(1, 2, true);
            string beforeHeader = File.ReadAllText(store.SlotPath(1), Encoding.UTF8);

            // Voices on + missing/unreadable save (null hash): counts as no match, loads nothing.
            var voicesOn = new VoiceSaveData(_root);
            Assert.False(voicesOn.LoadForSlot(1, null));
            Assert.Null(voicesOn.Get("heard:A"));

            // Voices off + missing previous save (null prevHash): does not rewrite header to adopt store.
            Assert.False(voicesOn.OnBeforeSaveWritten(1, newHash, null, false));
            Assert.Equal(beforeHeader, File.ReadAllText(store.SlotPath(1), Encoding.UTF8));

            // Save-state sidecar explicitly bypasses hash match and still loads.
            Assert.True(voicesOn.LoadState(1, 2, null));
            Assert.Equal("1", voicesOn.Get("heard:A"));

            // HashFile returns null without throwing for missing or unreadable paths.
            Assert.Null(VoiceSaveData.HashFile(Path.Combine(_root, "missing.dat")));
            Assert.Null(VoiceSaveData.HashFile(_root));
        }
    }
}
