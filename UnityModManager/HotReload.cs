using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace UnityModManagerNet
{
    public partial class UnityModManager
    {
        /// <summary>
        /// Hot add, reload and unload: watches the Mods folder while the game runs. A new mod folder loads, a mod
        /// whose dll changes reloads, and a mod whose folder goes away unloads. A change only counts once it holds
        /// still for one scan, so a build or copy still writing is left alone.
        /// </summary>
        static class HotReload
        {
            // ponytail: polls every 2 s on the main thread; a FileSystemWatcher if many mods make the scan show up.
            const float Interval = 2f;
            static float sNextScan;
            // Folder or dll path to the stamp it had when last loaded.
            static readonly Dictionary<string, long> sLoaded = new Dictionary<string, long>();
            // Folder or dll path to a changed stamp waiting to hold still.
            static readonly Dictionary<string, long> sPending = new Dictionary<string, long>();
            // New folders that could not be used, until they change again.
            static readonly Dictionary<string, long> sRejected = new Dictionary<string, long>();

            internal static void Poll()
            {
                if (!started || !Params.HotReload || string.IsNullOrEmpty(modsPath) || Time.realtimeSinceStartup < sNextScan)
                    return;
                sNextScan = Time.realtimeSinceStartup + Interval;
                try
                {
                    Scan();
                }
                catch (Exception e)
                {
                    Logger.LogException("HotReload", e);
                }
            }

            static void Scan()
            {
                foreach (var mod in modEntries.ToArray())
                {
                    var dir = mod.Path.TrimEnd(Path.DirectorySeparatorChar);
                    if (!Directory.Exists(dir))
                    {
                        if (Settled(dir, 0))
                            Remove(mod);
                        continue;
                    }
                    if (!mod.HasAssembly || string.IsNullOrEmpty(mod.Info.AssemblyName))
                        continue;
                    var dll = Path.Combine(dir, mod.Info.AssemblyName);
                    var stamp = Stamp(dll);
                    if (!sLoaded.TryGetValue(dll, out var loaded))
                    {
                        sLoaded[dll] = stamp;
                        continue;
                    }
                    if (stamp != loaded && stamp != 0 && Settled(dll, stamp))
                    {
                        sLoaded[dll] = stamp;
                        mod.Logger.Log("Changed on disk; hot reloading.");
                        mod.ReloadFromDisk();
                    }
                }

                var known = new HashSet<string>(modEntries.Select(m => m.Path.TrimEnd(Path.DirectorySeparatorChar)), StringComparer.OrdinalIgnoreCase);
                foreach (var dir in Directory.GetDirectories(modsPath))
                {
                    if (known.Contains(dir))
                        continue;
                    var stamp = FolderStamp(dir);
                    if (stamp == 0 || sRejected.TryGetValue(dir, out var rejected) && rejected == stamp || !Settled(dir, stamp))
                        continue;
                    Add(dir, stamp);
                }
            }

            static void Add(string dir, long stamp)
            {
                var mod = ReadMod(dir, id => FindMod(id) != null);
                if (mod == null)
                {
                    sRejected[dir] = stamp;
                    return;
                }
                sRejected.Remove(dir);
                var saved = Params.ModParams.Find(x => x.Id == mod.Info.Id);
                if (saved != null)
                {
                    mod.Enabled = saved.Enabled;
                    mod.Hotkey = saved.Hotkey ?? new KeyBinding();
                }
                modEntries.Add(mod);
                mod.Logger.Log("New mod folder; hot adding.");
                if (mod.Enabled)
                    mod.Active = true;
            }

            static void Remove(ModEntry mod)
            {
                mod.Logger.Log("Folder removed; hot unloading.");
                var since = DateTime.UtcNow.AddSeconds(-1);
                var unloaded = mod.Unload(false);
                // A mod that saves while turning off makes its folder again; only what it just wrote goes.
                var dir = mod.Path.TrimEnd(Path.DirectorySeparatorChar);
                try
                {
                    if (Directory.Exists(dir))
                    {
                        foreach (var file in Directory.GetFiles(dir))
                            if (File.GetLastWriteTimeUtc(file) >= since)
                                File.Delete(file);
                        if (Directory.GetFileSystemEntries(dir).Length == 0)
                            Directory.Delete(dir);
                    }
                }
                catch (Exception e)
                {
                    mod.Logger.Log($"Could not clean up '{dir}': {e.Message}");
                }
                if (!unloaded)
                    return;
                modEntries.Remove(mod);
                countMods--;
                UI.Instance?.ResetModSettings();
            }

            // True once a changed stamp is the same as the scan before.
            static bool Settled(string key, long stamp)
            {
                if (sPending.TryGetValue(key, out var pending) && pending == stamp)
                {
                    sPending.Remove(key);
                    return true;
                }
                sPending[key] = stamp;
                return false;
            }

            static long Stamp(string file)
            {
                var fi = new FileInfo(file);
                return fi.Exists ? fi.LastWriteTimeUtc.Ticks ^ fi.Length : 0;
            }

            static long FolderStamp(string dir)
            {
                long stamp = 0;
                foreach (var file in Directory.GetFiles(dir))
                    stamp = stamp * 31 + Stamp(file);
                return stamp;
            }
        }
    }
}
