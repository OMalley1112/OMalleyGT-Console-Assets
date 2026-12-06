// Diagnose why every AudioClip import fails ("Unspecified error during
// import of AudioClip") while textures and prefabs import fine: import a
// brand-new textbook PCM wav and an existing shipped wav, and report.
// Pass 2: ForceUpdate EVERY clip the builders reject - they were first
// imported while FSBTool64.exe was policy-blocked and are now stuck as
// cached failed artifacts (LoadAssetAtPath returns null with no import
// attempt in the log).
using System.IO;
using UnityEditor;
using UnityEngine;

public static class AudioProbe
{
    private static readonly string[] Clips =
    {
        "Assets/__audio_probe.wav",
        "Assets/Audio/omalley_loop.wav",
        "Assets/Audio/catsong.ogg",
        "Assets/Audio/jp_logo_song.ogg",
        "Assets/Audio/dragon-studio-purring-cat-401727.mp3",
        "Assets/cartoon-cat-v2-rig/dragon-studio-heartbeat-sound-372448.mp3",
        "Assets/ultrakill-minos-prime/MinosSong.mp3",
        "Assets/steam-logo/SteamSound.mp3",
        "Assets/Scythe Of The Dark Doom/freesound_community-lightning-tiger-god-loop-50249.mp3",
    };

    public static void Run()
    {
        Debug.Log("AUDIOPROBE projectVersion=" +
                  File.ReadAllText("ProjectSettings/ProjectVersion.txt").Trim().Replace("\n", " "));

        // Textbook PCM wav, written fresh: proves the encoder itself works.
        string probe = "Assets/__audio_probe.wav";
        int    rate  = 44100;
        int    n     = rate / 10;

        byte[] wav = new byte[44 + n * 2];

        System.Buffer.BlockCopy(System.Text.Encoding.ASCII.GetBytes("RIFF"), 0, wav, 0, 4);
        System.BitConverter.GetBytes(wav.Length - 8).CopyTo(wav, 4);
        System.Buffer.BlockCopy(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "), 0, wav, 8, 8);
        System.BitConverter.GetBytes(16).CopyTo(wav, 16);
        System.BitConverter.GetBytes((short)1).CopyTo(wav, 20);
        System.BitConverter.GetBytes((short)1).CopyTo(wav, 22);
        System.BitConverter.GetBytes(rate).CopyTo(wav, 24);
        System.BitConverter.GetBytes(rate * 2).CopyTo(wav, 28);
        System.BitConverter.GetBytes((short)2).CopyTo(wav, 32);
        System.BitConverter.GetBytes((short)16).CopyTo(wav, 34);
        System.Buffer.BlockCopy(System.Text.Encoding.ASCII.GetBytes("data"), 0, wav, 36, 4);
        System.BitConverter.GetBytes(n * 2).CopyTo(wav, 40);

        for (int i = 0; i < n; i++)
        {
            short s = (short)(Mathf.Sin(i * 0.1f) * 8000);
            System.BitConverter.GetBytes(s).CopyTo(wav, 44 + i * 2);
        }

        File.WriteAllBytes(probe, wav);

        foreach (string path in Clips)
        {
            if (!File.Exists(path))
            {
                Debug.Log("AUDIOPROBE " + path + " FILE MISSING");
                continue;
            }

            try
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                Debug.Log("AUDIOPROBE " + path + " clip=" + (c != null) +
                          (c != null ? " len=" + c.length.ToString("F2") : ""));
            }
            catch (System.Exception e)
            {
                Debug.Log("AUDIOPROBE " + path + " EXCEPTION " + e.GetType().Name + ": " + e.Message);
            }
        }

        AssetDatabase.DeleteAsset(probe);
        AssetDatabase.SaveAssets();
        Debug.Log("AUDIOPROBE done");
    }
}
