using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using WolvenKit.Common;

namespace WolvenKit.Modkit.RED4.Opus
{
    public class OpusTools
    {
        internal static string ResolveToolPath(string toolBaseName)
        {
            var exeName = OperatingSystem.IsWindows() ? $"{toolBaseName}.exe" : toolBaseName;
            var bundled = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "opus-tools", exeName);
            if (File.Exists(bundled))
            {
                return bundled;
            }

            return exeName;
        }

        public static OpusInfo? GetOpusInfo(IArchiveManager archiveManager, bool useProject)
        {
            var opusInfo = archiveManager.GetGameFile(@"base\sound\soundbanks\sfx_container.opusinfo", false, useProject);
            if (opusInfo == null)
            {
                return null;
            }

            var infoStream = new MemoryStream();
            opusInfo.Extract(infoStream);
            return new OpusInfo(infoStream);
        }

        public static IEnumerable<double> ExportAllOpus(OpusInfo info, IArchiveManager archiveManager, bool useMod, bool useProject, DirectoryInfo rawOutDir)
        {
            var maxPak = info.PackIndices.Max();
            var pakCount = maxPak + 1;
            double progress;

            for (var i = 0; i < pakCount; i++)
            {
                progress = (i + 1) / (double)pakCount;

                var opusPak = archiveManager.GetGameFile(@$"base\sound\soundbanks\sfx_container_{i}.opuspak", useMod, useProject);
                if (opusPak != null)
                {
                    var ms = new MemoryStream();
                    opusPak.Extract(ms);
                    info.WriteAllOpusFromPak(i, ms, rawOutDir);
                }

                yield return progress;
            }
        }

        public static bool ExportOpusUsingHash(OpusInfo info, IArchiveManager archiveManager, List<uint> ids, bool useMod, bool useProject, DirectoryInfo rawOutDir)
        {
            for (uint i = 0; i < info.OpusCount; i++)
            {
                if (ids.Contains(info.OpusHashes[i]))
                {
                    var opusPak = archiveManager.GetGameFile(@$"base\sound\soundbanks\sfx_container_{info.PackIndices[i]}.opuspak", useMod, useProject);
                    if (opusPak == null)
                    {
                        continue;
                    }

                    var ms = new MemoryStream();
                    opusPak.Extract(ms);

                    info.WriteOpusFromPak(ms, rawOutDir, i);
                }
            }

            return true;
        }

        public static bool ImportWavs(IArchiveManager archiveManager, List<string> wavFiles, DirectoryInfo rawInDir, DirectoryInfo modOutDir)
        {
            if (wavFiles.Count < 1)
            {
                return false;
            }

            var info = GetOpusInfo(archiveManager, true);
            if (info == null)
            {
                return false;
            }

            var foundIds = wavFiles.Select(wav => Convert.ToUInt32(Path.GetFileNameWithoutExtension(wav))).ToList();

            var validIds = new List<uint>();
            foreach (var id in foundIds)
            {
                for (var e = 0; e < info.OpusCount; e++)
                {
                    if (info.OpusHashes[e] == id)
                    {
                        validIds.Add(id);
                        break;
                    }
                }
            }
            if (validIds.Count < 1)
            {
                return false;
            }

            var opusEnc = ResolveToolPath("opusenc");
            var opusDec = ResolveToolPath("opusdec");
            var modDictionary = new Dictionary<int, Stream>();

            foreach (var id in validIds)
            {
                var name = Path.Combine(rawInDir.FullName, Convert.ToString(id) + ".opus");
                var wavName = Path.ChangeExtension(name, ".wav");

                RunTool(opusEnc, $"\"{wavName}\" \"{name}\" --serial 42 --quiet --padding 0 --vbr --comp 10 --framesize 20");
                RunTool(opusDec, $"\"{name}\" \"{wavName}\"");
                RunTool(opusEnc, $"\"{wavName}\" \"{name}\" --serial 42 --quiet --padding 0 --vbr --comp 10 --framesize 20");

                if (!File.Exists(name))
                {
                    continue;
                }

                for (var e = 0; e < info.OpusCount; e++)
                {
                    if (info.OpusHashes[e] != id)
                    {
                        continue;
                    }

                    int pakIdx = info.PackIndices[e];

                    if (!modDictionary.TryGetValue(pakIdx, out var modStream))
                    {
                        var opusPak = archiveManager.GetGameFile(@$"base\sound\soundbanks\sfx_container_{pakIdx}.opuspak", false, true);
                        if (opusPak == null)
                        {
                            throw new Exception();
                        }

                        modStream = new MemoryStream();
                        opusPak.Extract(modStream);

                        modDictionary.Add(pakIdx, modStream);
                    }

                    modDictionary[pakIdx] = info.WriteOpusToPak(new MemoryStream(File.ReadAllBytes(name)), modDictionary[pakIdx], id, new MemoryStream(File.ReadAllBytes(wavName)));
                }
            }

            var writeInfo = false;
            var soundbanksDir = Path.Combine(modOutDir.FullName, "base", "sound", "soundbanks");

            foreach (var (pakIdx, stream) in modDictionary)
            {
                Directory.CreateDirectory(soundbanksDir);
                var pakPath = Path.Combine(soundbanksDir, $"sfx_container_{pakIdx}.opuspak");
                stream.Position = 0;

                using var fs = File.Create(pakPath);
                stream.CopyTo(fs);

                writeInfo = true;
            }

            if (writeInfo)
            {
                Directory.CreateDirectory(soundbanksDir);
                info.WriteOpusInfo(new DirectoryInfo(soundbanksDir));

                return true;
            }

            return false;
        }

        private static void RunTool(string fileName, string arguments)
        {
            var proc = new ProcessStartInfo(fileName)
            {
                WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true,
            };
            using var p = Process.Start(proc);
            p?.WaitForExit();
        }
    }
}
