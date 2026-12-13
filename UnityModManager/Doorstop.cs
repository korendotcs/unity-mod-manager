using System;
using System.IO;

namespace Doorstop
{
    public class Entrypoint
    {
        public static void Start()
        {
            LoadNet48Harmony();
            Run();
        }

        // Separate so JIT-compiling Start does not load UnityModManager's types (and with them 0Harmony) before LoadNet48Harmony.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void Run()
        {
            UnpreloadDoorstop();
            UnityModManagerNet.UnityModManager.Installer.ApplyQueued();
            UnityModManagerNet.UnityModManager.Main();
        }

        /// <summary>
        /// The net35 Harmony carries its own ValueTuple, so Harmony internals that a .NET 4.x mod reverse-patches (JALib's
        /// MethodCreator.CreateReplacement) return a different type than the mod's stub: Mono rejects the IL. On a runtime
        /// whose mscorlib has ValueTuple, load the net48 build first, as official UMM ships; references bind to it by name.
        /// </summary>
        internal static void LoadNet48Harmony()
        {
            try
            {
                if (typeof(object).Assembly.GetType("System.ValueTuple`2") == null)
                    return;
                var path = Path.Combine(Path.Combine(Path.GetDirectoryName(typeof(Entrypoint).Assembly.Location), "net48"), "0Harmony.dll");
                if (File.Exists(path))
                    System.Reflection.Assembly.LoadFrom(path);
            }
            catch (Exception)
            {
                // The net35 build next to UnityModManager.dll still loads.
            }
        }

        /// <summary>
        /// run.sh preloads Doorstop into the game (LD_PRELOAD, DYLD_INSERT_LIBRARIES on macOS). It is loaded by now; a
        /// program a mod starts would get it too, and it breaks them: tar writes the archive to its output instead of
        /// extracting it, so ADOFAI Renderer's FFmpeg download hangs. Other preloads (the Steam overlay) stay.
        /// </summary>
        internal static void UnpreloadDoorstop()
        {
            foreach (var name in new[] { "LD_PRELOAD", "DYLD_INSERT_LIBRARIES" })
            {
                try
                {
                    var value = Environment.GetEnvironmentVariable(name);
                    if (string.IsNullOrEmpty(value) || value.IndexOf("doorstop", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    var kept = new System.Collections.Generic.List<string>();
                    var seps = name == "DYLD_INSERT_LIBRARIES" ? new[] { ':' } : new[] { ':', ' ' };
                    foreach (var lib in value.Split(seps, StringSplitOptions.RemoveEmptyEntries))
                        if (Path.GetFileName(lib).IndexOf("doorstop", StringComparison.OrdinalIgnoreCase) < 0)
                            kept.Add(lib);
                    Environment.SetEnvironmentVariable(name, kept.Count == 0 ? null : string.Join(":", kept.ToArray()));
                }
                catch (Exception)
                {
                    // Not worth failing the load over.
                }
            }
        }
    }
}
