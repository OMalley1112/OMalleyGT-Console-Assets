using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ExitGames.Client.Photon;
using GorillaNetworking;
using GorillaTag.Rendering;
using Photon.Pun;
using Photon.Realtime;
using Photon.Voice.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.Video;
using JoinType = GorillaNetworking.JoinType;
using Random = UnityEngine.Random;

namespace StupidTemplate.Classes.Console;

public class Console : MonoBehaviour
{
    private const string ResourceLocation = "Console";

    // RIFTIX's own admin cone icon (the neon logo), hosted in this repo's
    // icons folder - files.hamburbur.org cannot be added to. Regular and
    // super admins both wear it; the old Hamburbur burgers below only come
    // back as a fallback if the repo copy cannot be downloaded.
    private const string RiftixAdminIcon =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/icons/adminicon.png";

    private const string HamburburSuperAdminIcon = "https://files.hamburbur.org/HamburburSuperDuperAdmin.png";
    private const string HamburburAdminIcon      = "https://files.hamburbur.org/HamburburAdmin.png";

    public const byte ConsoleByte = 68;

    private const string AssetsURL =
            "https://raw.githubusercontent.com/Seralyth/Console/refs/heads/master/ServerData";

    // This menu's own assets (the Thor hammer) live in this repo - ServerData
    // above is Seralyth's and cannot be added to.
    private const string RiftixAssetsURL =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/bundles";

    // OMMALLEYGT's own Console fork: ServerData assets hosted there (travis)
    // are tried after Seralyth's copy and before our bundles folder.
    private const string OmalleyAssetsURL =
            "https://raw.githubusercontent.com/OMalley1112/Console/master/ServerData";

    public const string BlockedKey = "ConsoleBlocked";

    private static Console instance;

    private static readonly Dictionary<string, Texture2D> Textures = new();

    private static readonly Dictionary<string, AudioClip> Audios = new();

    private static readonly Dictionary<string, Color> MenuColors = new()
    {
            { "stupid", new Color32(255,   128, 0,   255) },
            { "ii's Stupid Template", new Color32(255,   128, 0,   255) },
            { "RIFTIX", new Color32(157,    78, 221, 255) },
            { "symex", new Color32(138,    43,  226, 255) },
            { "colossal", new Color32(204, 0,   255, 255) },
            { "ccm", new Color32(204,      0,   255, 255) },
            { "untitled", new Color32(45,  115, 175, 255) },
            { "genesis", Color.blue },
            { "console", Color.gray },
            { "resurgence", new Color32(113, 10,  10,  255) },
            { "grate", new Color32(195,      145, 110, 255) },
            { "sodium", new Color32(220,     208, 255, 255) },
            { "hamburbur", new Color(0.1694782f, 0.1504984f, 0.3584906f) },
            { "DamnThatsAlotOfInfo", Color.blue },
            { "ZlothY Nametag", Color.blue },
            { "ZlothY Dances", Color.blue },
            { "WalkSimulator", Color.blue },
    };

    public static long IsBlocked;

    private static readonly Dictionary<VRRig, float> ConfirmUsingDelay = [];

    public static float IndicatorDelay = 0f;

    public static readonly  Dictionary<string, AssetBundle> AssetBundlePool = [];
    public static readonly  Dictionary<int, ConsoleAsset>   ConsoleAssets   = [];

    // Mahoraga wheel hits: stamped with local time whenever a hand lands
    // on the asset or a "mahoraga-hit" arrives from another client, so the
    // MahoragaAnimate for that id can spin, bow and ring. One float per
    // asset id, cleared when the asset respawns.
    private static readonly Dictionary<int, float> MahoPulses = [];

    // Tornado roam snapshots: stamped by "tornado-sync" whenever the
    // client that owns the column publishes where it has walked to, and
    // read every frame by TornadoAnimate on every other client so the
    // column glides to the owner's position instead of teleporting on
    // each packet. One entry per asset id, left to expire on its own.
    private struct TornadoSnapshot
    {
        public Vector3    Position;
        public Quaternion Rotation;
        public float      Stamped;
    }

    private static readonly Dictionary<int, TornadoSnapshot> TornadoSync = [];
    private static readonly int                             Surface         = Shader.PropertyToID("_Surface");
    private static readonly int                             Blend           = Shader.PropertyToID("_Blend");
    private static readonly int                             SrcBlend        = Shader.PropertyToID("_SrcBlend");
    private static readonly int                             DstBlend        = Shader.PropertyToID("_DstBlend");
    private static readonly int                             ZWrite          = Shader.PropertyToID("_ZWrite");

    private readonly       Dictionary<VRRig, AdminIndicator> conePool        = new();

    private class AdminIndicator
    {
        public GameObject      Object;
        public Renderer        Renderer;
        public TextMeshProUGUI Text;
    }
    private readonly List<Player> excludedCones = [];

    private readonly Dictionary<VRRig, List<int>> indicatorDistanceList = new();
    private readonly List<VRRig>                  toRemove              = [];

    private Material  adminHamburburMaterial;
    private Texture2D adminHamburburTexture;

    private bool  adminIsScaling;
    private VRRig adminRigTarget;
    private float adminScale = 1f;

    private Coroutine laserCoroutine;

    private Coroutine shakeCoroutine;

    private Coroutine minosFlashCoroutine;

    private Coroutine smoothTeleportCoroutine;

    private Material  superAdminHamburburMaterial;
    private Texture2D superAdminHamburburTexture;

    private void Awake()
    {
        instance                                     =  this;
        PhotonNetwork.NetworkingClient.EventReceived += EventReceived;

        NetworkSystem.Instance.OnReturnedToSinglePlayer += ClearConsoleAssets;
        NetworkSystem.Instance.OnPlayerJoined           += SyncConsoleAssets;

        if (PlayerPrefs.HasKey(BlockedKey))
            IsBlocked = long.Parse(PlayerPrefs.GetString(BlockedKey));

        NetworkSystem.Instance.OnJoinedRoomEvent += BlockedCheck;

        if (!Directory.Exists(ResourceLocation))
            Directory.CreateDirectory(ResourceLocation);

        // The plate art arrives with a download, but a cone built before it
        // lands used to be assigned no material at all - Unity draws that as
        // its magenta error square and never repairs it. Build both materials
        // up front (still textureless) and stamp the icon on when it arrives.
        adminHamburburMaterial      = CreateAdminMaterial(null);
        superAdminHamburburMaterial = CreateAdminMaterial(null);

        instance.StartCoroutine(DownloadAdminTextures());
        instance.StartCoroutine(PreloadAssets());

        // Only touch the pipeline if it really is URP - otherwise this threw and
        // left the console half initialised.
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
        {
            pipeline.supportsCameraOpaqueTexture = true;
            pipeline.supportsCameraDepthTexture  = true;
        }
    }

    private void Update()
    {
        if (PhotonNetwork.InRoom)
        {
            // Try catches don't majorly impact performance unless an exception actually throws
            try
            {
                // ReSharper disable once ForeachCanBePartlyConvertedToQueryUsingAnotherGetEnumerator
                // Dict Enumerator is a struct
                foreach (KeyValuePair<VRRig, AdminIndicator> nametag in conePool)
                {
                    Player nametagPlayer = nametag.Key.Creator?.GetPlayerRef();

                    if (VRRigCache.ActiveRigs.Contains(nametag.Key)            &&
                        nametagPlayer != null                                  &&
                        HamburburData.Admins.ContainsKey(nametagPlayer.UserId) &&
                        !excludedCones.Contains(nametagPlayer))
                        continue;

                    Destroy(nametag.Value.Object);
                    toRemove.Add(nametag.Key);
                }

                // Cant remove whilst iterating dict
                foreach (VRRig rig in toRemove)
                    conePool.Remove(rig);

                toRemove.Clear();

                bool localIsSuperAdmin =
                        HamburburData.Admins.TryGetValue(PhotonNetwork.LocalPlayer.UserId, out string localAdminName) && HamburburData.HamburburSuperAdmins.Contains(localAdminName);
                
                foreach (Player player in PhotonNetwork.PlayerListOthers)
                {
                    if (!HamburburData.Admins.TryGetValue(player.UserId, out string adminName))
                        continue;

                    if (!localIsSuperAdmin && excludedCones.Contains(player))
                        continue;

                    VRRig playerRig = GetVRRigFromPlayer(player);

                    if (playerRig == null)
                        continue;

                    GameObject      adminConeObject;
                    TextMeshProUGUI adminNameText;
                    Renderer        adminConeRenderer;

                    if (conePool.TryGetValue(playerRig, out AdminIndicator coneData))
                    {
                        adminConeObject   = coneData.Object;
                        adminNameText     = coneData.Text;
                        adminConeRenderer = coneData.Renderer;
                    }
                    else
                    {
                        adminConeObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        Destroy(adminConeObject.GetComponent<Collider>());
                        
                        adminConeRenderer = adminConeObject.GetComponent<Renderer>();

                        // Gets created once for each new admin, does not impact performance
                        
                        GameObject canvasObj = new("AdminNameCanvas");
                        canvasObj.transform.SetParent(adminConeObject.transform, false);
                        canvasObj.transform.localPosition = new Vector3(0f, 0.6f, 0f);
                        canvasObj.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                        canvasObj.transform.localScale    = Vector3.one * 0.0035f;

                        Canvas canvas = canvasObj.AddComponent<Canvas>();
                        canvas.renderMode = RenderMode.WorldSpace;

                        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
                        scaler.dynamicPixelsPerUnit = 10f;

                        adminNameText = new GameObject("AdminNameText").AddComponent<TextMeshProUGUI>();
                        adminNameText.transform.SetParent(canvasObj.transform, false);
                        adminNameText.text             = adminName;
                        adminNameText.enableAutoSizing = true;
                        adminNameText.fontStyle        = FontStyles.Bold;
                        adminNameText.color            = playerRig.playerColor;
                        adminNameText.alignment        = TextAlignmentOptions.Center;

                        RectTransform textRect = adminNameText.GetComponent<RectTransform>();
                        textRect.anchoredPosition = Vector2.zero;
                        textRect.sizeDelta        = new Vector2(200f, 100f);

                        conePool.Add(playerRig, new AdminIndicator
                        {
                                Object   = adminConeObject,
                                Renderer = adminConeRenderer,
                                Text     = adminNameText,
                        });
                    }

                    // Dress the plate on every pass. Two bugs stacked up
                    // here: the material used to be assigned only at
                    // creation (null until the icon download landed), and
                    // the repair only fired when the plate held no material
                    // or no shader - but CreatePrimitive's cube ships with a
                    // default material whose shader is either valid (so the
                    // plate never got dressed: plain cube) or the magenta
                    // error shader (non-null, so the check passed it by).
                    // Assign our own material whenever the plate is not
                    // already wearing it.
                    Material plateMaterial =
                            HamburburData.HamburburSuperAdmins.Contains(adminName)
                                    ? superAdminHamburburMaterial
                                    : adminHamburburMaterial;

                    if (plateMaterial != null && plateMaterial.shader == null)
                        plateMaterial.shader = AdminPlateShader();

                    if (plateMaterial != null && plateMaterial.shader != null &&
                        adminConeRenderer.sharedMaterial != plateMaterial)
                    {
                        adminConeRenderer.sharedMaterial = plateMaterial;
                    }

                    // The cone keeps the logo's own neon colours - tinting it
                    // by the gorilla's colour muddied the purple and blue art.
                    // The name above it still matches the player.
                    adminNameText.color = playerRig.playerColor;

                    adminConeObject.transform.localScale =
                            new Vector3(0.4f, 0.4f, 0.0001f) * playerRig.scaleFactor;

                    adminConeObject.transform.position =
                            playerRig.bodyRenderer.transform.TransformPoint(0f, 1f, 0f);

                    adminConeObject.transform.LookAt(
                            GorillaTagger.Instance.headCollider.transform.position
                    );

                    Vector3 rot = adminConeObject.transform.rotation.eulerAngles;
                    rot += new Vector3(0f, 0f, Mathf.Sin(Time.time * 2f) * 25f);

                    adminConeObject.transform.rotation = Quaternion.Euler(rot);
                }

                // Admin serversided scale
                if (adminIsScaling && adminRigTarget != null)
                {
                    adminRigTarget.NativeScale = adminScale;
                    if (Mathf.Approximately(adminScale, 1f))
                        adminIsScaling = false;
                }
            }
            catch
            {
                // ignored
            }
        }
        else
        {
            if (conePool.Count > 0)
            {
                foreach (KeyValuePair<VRRig, AdminIndicator> cone in conePool)
                    Destroy(cone.Value.Object);

                conePool.Clear();
            }
        }

        Menu.ConsoleAssetPages.UpdateSteamIcon();
        Menu.ConsoleAssetPages.HolyPictureTick();
        Menu.ConsoleAssetPages.CountdownTick();
        Menu.ConsoleAssetPages.CountdownFinaleTick();
        Menu.ConsoleAssetPages.CowboyTick();
        Menu.ConsoleAssetPages.SsgTick();
        Menu.ConsoleAssetPages.BfgTick();
        Menu.ConsoleAssetPages.Bfg10kTick();
        Menu.ConsoleAssetPages.ShieldTick();
        Menu.ConsoleAssetPages.RipperTick();
        SanitizeConsoleAssets();
    }

    public void OnDisable() =>
            PhotonNetwork.NetworkingClient.EventReceived -= EventReceived;
    
    // Shader.Find can come back empty for "Universal Render Pipeline/Unlit"
    // in a given build of the game, and a material built from a null shader
    // draws as Unity's magenta error square. Any one of these is enough to
    // show the plate's logo, so chain them and take the first that answers.
    private static Shader AdminPlateShader() =>
            Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Unlit/Texture")
            ?? Shader.Find("Sprites/Default")
            ?? Shader.Find("Standard");

    private Material CreateAdminMaterial(Texture texture)
    {
        Shader shader = AdminPlateShader();

        if (shader == null)
        {
            Log("No usable shader for the admin plate.");

            return null;
        }

        Material material = new(shader);

        ApplyPlateTexture(material, texture);

        // Only the URP shaders carry these; a fallback such as
        // Sprites/Default would warn about every missing property.
        // String based property lookup is inefficient
        if (material.HasProperty(Surface))
            material.SetFloat(Surface, 1);

        if (material.HasProperty(Blend))
            material.SetFloat(Blend, 0);

        if (material.HasProperty(SrcBlend))
            material.SetFloat(SrcBlend, (float)BlendMode.SrcAlpha);

        if (material.HasProperty(DstBlend))
            material.SetFloat(DstBlend, (float)BlendMode.OneMinusSrcAlpha);

        if (material.HasProperty(ZWrite))
            material.SetFloat(ZWrite, 0);

        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.renderQueue = (int)RenderQueue.Transparent;

        return material;
    }

    // Material.mainTexture only speaks _MainTex, but the shaders this chain
    // can land on name their albedo _BaseMap (URP) - so the icon silently
    // never arrived on exactly the shaders we preferred. Stamp both names,
    // guarded, so whichever one the landed shader carries gets the art.
    private static void ApplyPlateTexture(Material material, Texture texture)
    {
        if (material == null)
            return;

        material.mainTexture = texture;

        if (material.HasProperty("_BaseMap"))
            material.SetTexture("_BaseMap", texture);

        if (material.HasProperty("_MainTex"))
            material.SetTexture("_MainTex", texture);
    }
    
    // These four used to be empty stubs, so every console event that reached them
    // silently did nothing. They are wired up to the menu now.

    private void SendNotification(string text, int sendTime = 1000) =>
            Notifications.NotifiLib.SendNotification(text);

    private void EnableMod(string mod, bool enable)
    {
        ButtonInfo button = Menu.Buttons.GetIndex(mod);

        if (button == null)
        {
            Log($"{Constants.Name} // Console asked for unknown mod '{mod}'.");
            return;
        }

        if (button.mode != ButtonMode.Toggle)
            return;

        if (button.enabled == enable)
            return;

        Menu.Main.Toggle(button);
    }

    private void ToggleMod(string mod)
    {
        ButtonInfo button = Menu.Buttons.GetIndex(mod);

        if (button == null)
        {
            Log($"{Constants.Name} // Console asked for unknown mod '{mod}'.");
            return;
        }

        if (button.mode != ButtonMode.Toggle)
            return;

        Menu.Main.Toggle(button);
    }

    private void ConfirmUsing(string id, string version, string menuName)
    {
        VRRig  rig      = GetVRRigFromId(id);
        string playerName = rig?.Creator?.NickName;

        if (string.IsNullOrEmpty(playerName))
            playerName = "Unknown player";

        Notifications.NotifiLib.SendNotification(
                "<color=grey>[</color><color=yellow>ADMIN</color><color=grey>]</color> "  +
                $"{playerName} is using <color=purple>{menuName}</color> v{version}");

        Log($"{Constants.Name} // {playerName} confirmed using {menuName} v{version}.");
    }

    private static void Log(string text) => Debug.Log(text);

    public static void LoadConsole()
    {
        // Idempotent: HamburburData calls this once the admin list loads, and the
        // admin mods call it on demand. Creating it twice would double-subscribe
        // the Photon event handler.
        if (instance != null)
            return;

        new GameObject("stupid_Console").AddComponent<Console>();
    }

    private string SanitizeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        string justName = Path.GetFileName(fileName);

        return string.IsNullOrWhiteSpace(justName)
                       ? null
                       : Path.GetInvalidFileNameChars()
                             .Aggregate(justName, (current, c) => current.Replace(c.ToString(), ""));
    }

    private IEnumerator GetTextureResource(string url, Action<Texture2D> onComplete = null)
    {
        if (!Textures.TryGetValue(url, out Texture2D texture))
        {
            string fileName =
                    $"{ResourceLocation}/{SanitizeFileName(Uri.UnescapeDataString(url.Split("/")[^1]))}";

            if (File.Exists(fileName))
                File.Delete(fileName);

            Log($"Downloading {fileName}");
            using HttpClient client       = new();
            Task<byte[]>     downloadTask = client.GetByteArrayAsync(url);

            while (!downloadTask.IsCompleted)
                yield return null;

            if (downloadTask.Exception != null)
            {
                Log("Failed to download texture: " + downloadTask.Exception);

                yield break;
            }

            byte[] downloadedData = downloadTask.Result;
            Task   writeTask      = File.WriteAllBytesAsync(fileName, downloadedData);

            while (!writeTask.IsCompleted)
                yield return null;

            if (writeTask.Exception != null)
            {
                Log("Failed to save texture: " + writeTask.Exception);

                yield break;
            }

            Task<byte[]> readTask = File.ReadAllBytesAsync(fileName);

            while (!readTask.IsCompleted)
                yield return null;

            if (readTask.Exception != null)
            {
                Log("Failed to read texture file: " + readTask.Exception);

                yield break;
            }

            byte[] bytes = readTask.Result;
            texture = new Texture2D(2, 2);

            // LoadImage swallows bad bytes and hands back an untouched
            // 2x2 texture - say so instead of caching a blank forever.
            if (!texture.LoadImage(bytes))
            {
                Log($"Failed to decode texture: {fileName}");

                yield break;
            }
        }

        Textures[url] = texture;
        onComplete?.Invoke(texture);
    }

    private IEnumerator GetSoundResource(string url, Action<AudioClip> onComplete = null)
    {
        if (!Audios.TryGetValue(url, out AudioClip audio))
        {
            string fileName =
                    $"{ResourceLocation}/{SanitizeFileName(Uri.UnescapeDataString(url.Split("/")[^1]))}";

            if (File.Exists(fileName))
                File.Delete(fileName);

            Log($"Downloading {fileName}");
            using HttpClient client       = new();
            Task<byte[]>     downloadTask = client.GetByteArrayAsync(url);

            while (!downloadTask.IsCompleted)
                yield return null;

            if (downloadTask.Exception != null)
            {
                Log("Failed to download texture: " + downloadTask.Exception);

                yield break;
            }

            byte[] downloadedData = downloadTask.Result;
            Task   writeTask      = File.WriteAllBytesAsync(fileName, downloadedData);

            while (!writeTask.IsCompleted)
                yield return null;

            if (writeTask.Exception != null)
            {
                Log("Failed to save texture: " + writeTask.Exception);

                yield break;
            }

            string filePath = Assembly.GetExecutingAssembly().Location.Split("BepInEx\\")[0] + fileName;

            Log($"Loading audio from {filePath}");

            using UnityWebRequest audioRequest = UnityWebRequestMultimedia.GetAudioClip(
                    $"file://{filePath}",
                    GetAudioType(GetFileExtension(fileName))
            );

            yield return audioRequest.SendWebRequest();

            if (audioRequest.result != UnityWebRequest.Result.Success)
            {
                Log("Failed to load audio: " + audioRequest.error);

                yield break;
            }

            audio = DownloadHandlerAudioClip.GetContent(audioRequest);
        }

        Audios[url] = audio;
        onComplete?.Invoke(audio);
    }

    private IEnumerator PlaySoundMicrophone(AudioClip sound)
    {
        GorillaTagger.Instance.myRecorder.SourceType = Recorder.InputSourceType.AudioClip;
        GorillaTagger.Instance.myRecorder.AudioClip  = sound;
        GorillaTagger.Instance.myRecorder.RestartRecording(true);
        GorillaTagger.Instance.myRecorder.DebugEchoMode = true;

        yield return new WaitForSeconds(sound.length + 0.4f);

        GorillaTagger.Instance.myRecorder.SourceType = Recorder.InputSourceType.Microphone;
        GorillaTagger.Instance.myRecorder.AudioClip  = null;
        GorillaTagger.Instance.myRecorder.RestartRecording(true);
        GorillaTagger.Instance.myRecorder.DebugEchoMode = false;
    }

    private IEnumerator DownloadAdminTextures()
    {
        // One download serves both ranks now: the cone over an admin's head
        // shows RIFTIX's neon logo whether they are a super admin or not.
        yield return DownloadAdminTexture(
                RiftixAdminIcon,
                texture => adminHamburburTexture = texture
        );

        superAdminHamburburTexture = adminHamburburTexture;

        // If the repo copy is unreachable, fall back to the old Hamburbur
        // burgers instead of leaving a blank square over admins' heads.
        if (adminHamburburTexture == null)
        {
            yield return DownloadAdminTexture(
                    HamburburAdminIcon,
                    texture => adminHamburburTexture = texture
            );

            yield return DownloadAdminTexture(
                    HamburburSuperAdminIcon,
                    texture => superAdminHamburburTexture = texture
            );
        }

        if (superAdminHamburburTexture == null)
            superAdminHamburburTexture = adminHamburburTexture;

        // The materials already exist (built in Awake, so no cone is ever
        // left holding a null one) - just dress them in what arrived.
        ApplyPlateTexture(adminHamburburMaterial, adminHamburburTexture);
        ApplyPlateTexture(superAdminHamburburMaterial, superAdminHamburburTexture);
    }

    private IEnumerator DownloadAdminTexture(string url, Action<Texture2D> onComplete)
    {
        if (Textures.TryGetValue(url, out Texture2D cachedTexture))
        {
            onComplete?.Invoke(cachedTexture);

            yield break;
        }

        Log($"Downloading {url}");

        using HttpClient client       = new();
        Task<byte[]>     downloadTask = client.GetByteArrayAsync(url);

        while (!downloadTask.IsCompleted)
            yield return null;

        // A canceled task (HttpClient's timeout) reports no Exception but
        // throws on .Result, which would kill this coroutine outright.
        if (downloadTask.IsCanceled || downloadTask.Exception != null)
        {
            Log("Failed to download texture: " +
                (downloadTask.Exception?.ToString() ?? "canceled"));

            yield break;
        }

        byte[] bytes = downloadTask.Result;

        Texture2D texture = new(2, 2);
        bool      loaded  = texture.LoadImage(bytes);

        if (!loaded)
        {
            Log("Failed to load texture from downloaded bytes.");

            yield break;
        }

        Textures[url] = texture;
        onComplete?.Invoke(texture);
    }

    private string GetFileExtension(string fileName) =>
            fileName.ToLower().Split(".")[fileName.Split(".").Length - 1];

    private AudioType GetAudioType(string extension) => extension.ToLower() switch
                                                        {
                                                                "mp3"  => AudioType.MPEG,
                                                                "wav"  => AudioType.WAV,
                                                                "ogg"  => AudioType.OGGVORBIS,
                                                                "aiff" => AudioType.AIFF,
                                                                var _  => AudioType.WAV,
                                                        };

    private IEnumerator PreloadAssets()
    {
        using UnityWebRequest request = UnityWebRequest.Get($"{AssetsURL}/PreloadedAssets.txt");

        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
            yield break;

        string returnText = request.downloadHandler.text;

        foreach (string assetBundle in returnText.Split("\n"))
            if (assetBundle.Length > 0)
                instance.StartCoroutine(PreloadAssetBundle(assetBundle));
    }

    private float GetIndicatorDistance(VRRig rig)
    {
        if (indicatorDistanceList.ContainsKey(rig))
        {
            if (indicatorDistanceList[rig][0] == Time.frameCount)
            {
                indicatorDistanceList[rig].Add(Time.frameCount);

                return 0.3f + indicatorDistanceList[rig].Count * 0.5f;
            }

            indicatorDistanceList[rig].Clear();
            indicatorDistanceList[rig].Add(Time.frameCount);

            return 0.3f + indicatorDistanceList[rig].Count * 0.5f;
        }

        indicatorDistanceList.Add(rig, [Time.frameCount,]);

        return 0.8f;
    }

    public static Color GetMenuTypeName(string type) =>
            MenuColors.TryGetValue(type, out Color typeName) ? typeName : Color.red;

    private Player GetMasterAdministrator() => PhotonNetwork.PlayerList
                                                            .Where(player =>
                                                                           HamburburData.Admins.ContainsKey(
                                                                                   player.UserId))
                                                            .OrderBy(player => player.ActorNumber)
                                                            .FirstOrDefault();

    private void LightningStrike(Vector3 position)
    {
        Color color = Color.cyan;

        GameObject   line  = new("LightningOuter");
        LineRenderer liner = line.AddComponent<LineRenderer>();
        liner.startColor    = color;
        liner.endColor      = color;
        liner.startWidth    = 0.25f;
        liner.endWidth      = 0.25f;
        liner.positionCount = 5;
        liner.useWorldSpace = true;
        Vector3 victim = position;
        for (int i = 0; i < 5; i++)
        {
            VRRig.LocalRig.PlayHandTapLocal(68, false, 0.25f);
            VRRig.LocalRig.PlayHandTapLocal(68, true,  0.25f);

            liner.SetPosition(i, victim);
            victim += new Vector3(Random.Range(-5f, 5f), 5f, Random.Range(-5f, 5f));
        }

        liner.material.shader = Shader.Find("GUI/Text Shader");
        Destroy(line, 2f);

        GameObject   line2  = new("LightningInner");
        LineRenderer liner2 = line2.AddComponent<LineRenderer>();
        liner2.startColor    = Color.white;
        liner2.endColor      = Color.white;
        liner2.startWidth    = 0.15f;
        liner2.endWidth      = 0.15f;
        liner2.positionCount = 5;
        liner2.useWorldSpace = true;
        for (int i = 0; i < 5; i++)
            liner2.SetPosition(i, liner.GetPosition(i));

        liner2.material.shader      = Shader.Find("GUI/Text Shader");
        liner2.material.renderQueue = liner.material.renderQueue + 1;
        Destroy(line2, 2f);
    }

    // King Minos's song ends: a white lamp on his chest for anyone looking
    // his way, plus a brief flash in front of your own camera for everyone
    // else - a short pop that eases off fast, not a white sheet that sits
    // on your face (peak alpha 0.8 so the room stays visible through it,
    // 0.1 s hold, then gone in just over a second). The owner fires this
    // once as "minosflash"; every client runs it locally off the event,
    // so the blind lands on the whole room at the same moment.
    private IEnumerator MinosFlash(Vector3 position)
    {
        GameObject lampObject = new("MinosFlashLight");
        lampObject.transform.position = position + Vector3.up * 1.2f;

        Light lamp = lampObject.AddComponent<Light>();
        lamp.type      = LightType.Point;
        lamp.color     = Color.white;
        lamp.range     = 20f;
        lamp.intensity = 4f;

        GameObject   sheet         = null;
        Material     sheetMaterial = null;

        Camera cam = Camera.main;

        if (cam != null)
        {
            sheet = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(sheet.GetComponent<Collider>());

            sheet.name = "MinosFlashSheet";
            sheet.transform.SetParent(cam.transform, false);
            sheet.transform.localPosition = new Vector3(0f, 0f, 0.25f);
            sheet.transform.localRotation = Quaternion.identity;
            sheet.transform.localScale    = new Vector3(0.6f, 0.6f, 1f);

            Renderer renderer = sheet.GetComponent<Renderer>();
            sheetMaterial     = new Material(FlashShader());
            renderer.material          = sheetMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows    = false;
            sheetMaterial.renderQueue  = 4000;
        }

        const float duration = 1.3f;
        const float hold     = 0.1f;
        const float peak     = 0.8f;

        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            // A short bright pop, then ease the eye back down quickly.
            float fade = elapsed < hold
                                 ? 1f
                                 : 1f - Mathf.Clamp01((elapsed - hold) / (duration - hold));

            lamp.intensity = 4f * fade;

            if (sheetMaterial != null)
                sheetMaterial.color = new Color(1f, 1f, 1f, peak * fade);

            yield return null;
        }

        Destroy(lampObject);

        if (sheet != null)
            Destroy(sheet);

        minosFlashCoroutine = null;
    }

    // Same chaining rule as the admin plate: a material built from a null
    // shader draws as Unity's magenta error square, so take the first
    // transparent unlit shader that answers.
    private static Shader FlashShader() =>
            Shader.Find("Sprites/Default")
            ?? Shader.Find("GUI/Text Shader")
            ?? Shader.Find("Unlit/Texture");

    // ---------------------------------------------------------------------
    // King Minos's animation: additive life for the length of his song.
    // Each bone's rolled stance is captured at spawn and re-based every
    // frame, so the motion rides ON TOP of whichever pose the room picked
    // instead of flattening it. Offsets are designed in the asset's own
    // wrapper space (he faces wrapper +Z there) and mapped through the
    // wrapper's current world rotation, so the sway stays relative to how
    // he stands in the room - not to the room's axes. Amplitude starts at
    // zero (no jump), eases in over two and a half seconds behind a
    // rear-back, chin-up roar, then breathes and sways until the last
    // three seconds of the 63 second clip, where he settles back into the
    // still stance. Runs locally on every client that receives the spawn,
    // so no bone data ever crosses the network.
    // ---------------------------------------------------------------------
    private IEnumerator MinosAnimate(GameObject target)
    {
        if (target == null)
            yield break;

        // Bone, sway amplitude (degrees per axis), phase, rate (rad/s).
        // Wrapper-space axes: +X leans him forward, +Y turns him, +Z tips
        // him sideways; on the arms +X swings them forward/back and +Z
        // opens them out from the body.
        (string name, Vector3 amp, Vector3 phase, Vector3 rate)[] spec =
        {
                ("Spine",          new Vector3(2.2f, 3.0f, 2.2f), new Vector3(0.0f, 0.9f, 1.8f), new Vector3(1.60f, 1.10f, 1.30f)),
                ("Neck",           new Vector3(3.5f, 8.0f, 1.5f), new Vector3(1.2f, 0.4f, 2.1f), new Vector3(1.00f, 0.70f, 0.90f)),
                ("Head",           new Vector3(1.8f, 3.5f, 1.0f), new Vector3(0.5f, 1.6f, 0.7f), new Vector3(1.10f, 1.30f, 1.20f)),
                ("UpperArm_Right", new Vector3(3.0f, 2.0f, 4.5f), new Vector3(2.0f, 0.3f, 1.1f), new Vector3(1.30f, 1.00f, 1.50f)),
                ("LowerArm_Right", new Vector3(6.0f, 2.0f, 2.0f), new Vector3(0.6f, 1.4f, 2.4f), new Vector3(1.70f, 1.20f, 1.30f)),
                ("UpperArm_Left",  new Vector3(3.0f, 2.0f, 4.5f), new Vector3(3.1f, 1.9f, 0.2f), new Vector3(1.25f, 1.10f, 1.40f)),
                ("LowerArm_Left",  new Vector3(7.0f, 2.0f, 2.0f), new Vector3(1.7f, 0.8f, 2.9f), new Vector3(1.60f, 1.00f, 1.40f)),
        };

        Transform[]  bones     = new Transform[spec.Length];
        Quaternion[] baseLocal = new Quaternion[spec.Length];
        Vector3[]    amps      = new Vector3[spec.Length];
        Vector3[]    phases    = new Vector3[spec.Length];
        Vector3[]    rates     = new Vector3[spec.Length];

        for (int i = 0; i < spec.Length; i++)
        {
            bones[i] = FindDeep(target.transform, spec[i].name);

            if (bones[i] == null)
                continue;

            baseLocal[i] = bones[i].localRotation;
            amps[i]      = spec[i].amp;
            phases[i]    = spec[i].phase;
            rates[i]     = spec[i].rate;
        }

        Transform wrapper   = target.transform;
        Transform model     = FindDeep(wrapper, "Model");
        Vector3   modelBase = model != null ? model.localPosition : Vector3.zero;

        const float intro   = 2.5f;                 // ease in from stillness
        const float songEnd = 63f;                  // the 0:27-1:30 clip
        const float outro   = 3f;                   // settle over the tail

        float t = 0f;

        while (target != null && t < songEnd)
        {
            t += Time.deltaTime;

            float ease = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / intro)) *
                         (1f - Mathf.SmoothStep(0f, 1f,
                                                 Mathf.Clamp01((t - (songEnd - outro)) / outro)));

            // Opening flourish: over the first three seconds he rears back
            // with his chin up - the boss intro - then settles into sway.
            float flare = Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 3f));

            Quaternion wrapperRot   = wrapper.rotation;
            Quaternion wrapperRotInv = Quaternion.Inverse(wrapperRot);

            for (int i = 0; i < spec.Length; i++)
            {
                Transform bone = bones[i];

                if (bone == null)
                    continue;

                Vector3 e = new(amps[i].x * Mathf.Sin(t * rates[i].x + phases[i].x),
                                amps[i].y * Mathf.Sin(t * rates[i].y + phases[i].y),
                                amps[i].z * Mathf.Sin(t * rates[i].z + phases[i].z));

                e *= ease;

                if (i == 0)
                    e.x -= 7f * flare;             // spine: chest out, back arched
                else if (i == 1)
                    e.x -= 9f * flare;             // neck: chin up with the roar

                // Where the bone would stand in its parent with this stance
                // re-applied (parents earlier in the list are already moving),
                // pulled into wrapper space, swung by the wrapper-space
                // offset, then written back out in world space - the same
                // world-turn trick the pose baking uses, carried live down
                // the hierarchy.
                Quaternion current = bone.parent != null
                                             ? bone.parent.rotation * baseLocal[i]
                                             : baseLocal[i];

                bone.rotation = wrapperRot * Quaternion.Euler(e) * wrapperRotInv * current;
            }

            if (model != null)
                model.localPosition = modelBase + Vector3.up * (Mathf.Sin(t * 1.5f) * 0.012f * ease);

            yield return null;
        }

        // Park him back in the stance the room rolled.
        for (int i = 0; i < spec.Length; i++)
            if (bones[i] != null)
                bones[i].localRotation = baseLocal[i];

        if (model != null)
            model.localPosition = modelBase;
    }

    // Mahoraga's dharma wheel. On spawn the body rises out of the ground
    // and plants itself; from then on ONLY the wheel moves - it turns on
    // its own and, when a player's hand lands on the figure, cranks hard
    // like the adaptation spin in the show while the baked strike rings.
    // The body itself never moves: no bow, no sway, just the wheel. Hit
    // detection runs off renderer bounds locally on each client; a real
    // hit broadcasts "mahoraga-hit" so every client spins and rings
    // together. Runs on every client that receives the spawn, like
    // MinosAnimate - only the pulse timestamps cross the wire.
    private IEnumerator MahoragaAnimate(int id, GameObject target)
    {
        if (target == null)
            yield break;

        // A respawn must not inherit the previous body's last pulse.
        MahoPulses.Remove(id);

        Transform ring   = FindDeep(target.transform, "ring");
        Transform holder = FindDeep(target.transform, "Mahoraga");
        Transform sound  = FindDeep(target.transform, "Sound");

        AudioSource strike = sound != null ? sound.GetComponent<AudioSource>() : null;

        if (ring == null)
            Log("Mahoraga: ring bone missing - the wheel will not turn");

        Quaternion ringBase = ring != null ? ring.localRotation : Quaternion.identity;

        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);

        float ringAngle = 0f;
        float speed     = 54f;
        float fastUntil = 0f;
        float lastPulse = 0f;
        float nextProbe = 0f;
        float lastRing  = -10f;

        bool leftInside  = false;
        bool rightInside = false;

        // Rise out of the ground on spawn: the holder starts fully buried
        // and eases up to its planted spot, so the figure erupts through
        // the floor instead of popping in. Measured from the renderers
        // once at rest, with a hard fallback if they are not ready yet.
        Vector3 holderBasePos = holder != null ? holder.localPosition : Vector3.zero;
        float   bury          = 4.3f;
        float   riseT         = 0f;

        if (renderers.Length > 0 && renderers[0] != null)
        {
            Bounds body = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
                if (renderers[i] != null)
                    body.Encapsulate(renderers[i].bounds);

            if (body.size.y > 1f)
                bury = body.size.y + 0.3f;
        }

        if (holder != null)
            holder.localPosition = holderBasePos + Vector3.down * bury;

        while (target != null)
        {
            float dt = Time.deltaTime;

            // A hit - ours or another client's - arrives as a fresh stamp.
            if (MahoPulses.TryGetValue(id, out float pulse) && pulse > lastPulse)
            {
                lastPulse = pulse;

                // Floor on the interval so two clients whose hands overlap
                // cannot machine-gun the strike.
                if (Time.time - lastRing > 0.25f)
                {
                    lastRing  = Time.time;
                    fastUntil = Time.time + 2.5f;

                    if (strike != null)
                    {
                        strike.Stop();
                        strike.Play();
                    }
                }
            }

            // Like the show: the wheel cranks at full speed while it is
            // adapting - every hit extends that window - ramps up hard,
            // then winds back down slowly to the resting turn instead of
            // stopping dead.
            float cruise = Time.time < fastUntil ? 1200f : 54f;

            speed = Mathf.MoveTowards(speed, cruise, (cruise > speed ? 3000f : 320f) * dt);
            ringAngle += speed * dt;

            if (ring != null)
                ring.localRotation = ringBase * Quaternion.Euler(ringAngle, 0f, 0f);

            // The rise: ease-out-back overshoots the floor slightly before
            // settling, ending exactly at the resting spot.
            if (riseT < 1f && holder != null)
            {
                riseT = Mathf.Min(1f, riseT + dt / 1.7f);

                holder.localPosition =
                        holderBasePos + Vector3.down * (bury * (1f - EaseOutBack(riseT)));
            }

            // Hands against the renderer bounds a few times a second.
            // Rising edge only: brushing past rings once, resting a hand
            // inside does not ring forever.
            if (Time.time >= nextProbe)
            {
                nextProbe = Time.time + 0.08f;

                GorillaTagger gt = GorillaTagger.Instance;

                if (gt != null)
                {
                    Bounds area = default;
                    bool   live = false;

                    foreach (Renderer r in renderers)
                    {
                        if (r == null)
                            continue;

                        if (!live)
                        {
                            area = r.bounds;
                            live = true;
                        }
                        else
                        {
                            area.Encapsulate(r.bounds);
                        }
                    }

                    if (live)
                    {
                        area.Expand(0.12f);

                        bool left  = gt.leftHandTransform  != null &&
                                     area.Contains(gt.leftHandTransform.position);
                        bool right = gt.rightHandTransform != null &&
                                     area.Contains(gt.rightHandTransform.position);

                        if ((left && !leftInside) || (right && !rightInside))
                            ExecuteCommand("mahoraga-hit", ReceiverGroup.All, id);

                        leftInside  = left;
                        rightInside = right;
                    }
                }
            }

            yield return null;
        }
    }

    // The tornado's whole life, run on every client that receives the
    // spawn. The client that spawned it owns the walk: it picks a fresh
    // waypoint every few seconds, strolls to it at a walking pace,
    // raycasts the ground under every step so the column never floats or
    // sinks, spins its whole body the whole time and publishes where it
    // ended up as "tornado-sync". Every other client does the opposite -
    // it simulates nothing and only glides to the last snapshot, so two
    // clients never disagree about where the column is. The pull runs on
    // the owner alone, which means it drags in whoever pressed the
    // button and nobody else.
    private IEnumerator TornadoAnimate(int id, GameObject target)
    {
        const float spinDegrees = 95f;    // whole-body yaw, a little over a turn every four seconds
        const float walkSpeed   = 1.15f;  // slow stroll - slower than a player runs
        const float roamRadius  = 14f;    // how far from where it planted itself it will go
        const float syncEvery   = 0.35f;

        if (target == null)
            yield break;

        bool owner = Menu.ConsoleAssetPages.OwnsTornado(id);

        Vector3 planted   = target.transform.position;
        Vector3 waypoint  = planted;
        float   yaw       = target.transform.eulerAngles.y;
        float   nextWaypoint = Time.time + 3f;
        float   nextSync     = 0f;

        while (target != null)
        {
            float dt = Time.deltaTime;

            if (owner)
            {
                yaw += spinDegrees * dt;

                if (Time.time >= nextWaypoint)
                {
                    nextWaypoint = Time.time + Random.Range(6f, 11f);
                    waypoint     = TornadoWaypoint(planted, roamRadius);
                }

                Vector3 here = target.transform.position;
                Vector3 to   = waypoint - here;
                to.y = 0f;

                if (to.sqrMagnitude > 0.09f)
                {
                    Vector3 step = here + to.normalized * (walkSpeed * dt);

                    if (Physics.Raycast(step + Vector3.up * 5f, Vector3.down, out RaycastHit ground, 14f))
                        step.y = ground.point.y;

                    target.transform.position = step;
                }

                target.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

                if (Time.time >= nextSync)
                {
                    nextSync = Time.time + syncEvery;

                    ExecuteCommand("tornado-sync", ReceiverGroup.All, id,
                            target.transform.position, target.transform.rotation);
                }

                PullTornadoSpawner(target.transform.position);
            }
            else if (TornadoSync.TryGetValue(id, out TornadoSnapshot snapshot))
            {
                // Ease toward the owner's snapshot rather than snapping to
                // it: the packets arrive a few times a second and a hard
                // set at that rate reads as the column stuttering along.
                float follow = 1f - Mathf.Exp(-9f * dt);

                target.transform.position = Vector3.Lerp(target.transform.position, snapshot.Position, follow);
                target.transform.rotation = Quaternion.Slerp(target.transform.rotation, snapshot.Rotation, follow);
            }

            yield return null;
        }
    }

    // The 2026 Peak's whole life, run on every client that receives the
    // spawn. Nothing crosses the wire: the entrance, the orbiting cards,
    // the breathing screen and the floating logo are pure functions of
    // time, so every client's copy moves identically. The fade-out is
    // the one local part - the client that pressed the button raises
    // ConsoleAssetPages.PeakFadeRequested, this loop watches it, and the
    // asset-destroy only goes out once the last card has faded, so the
    // room sees the whole slow fade rather than a pop.
    private IEnumerator PeakAnimate(int id, GameObject target)
    {
        if (target == null)
            yield break;

        Transform stage = target.transform.Find("Stage");

        if (stage == null)
            yield break;

        Transform screenT = stage.Find("Screen");
        Transform logoT   = stage.Find("Logo");
        Transform cardsT  = stage.Find("Cards");

        if (screenT == null || logoT == null || cardsT == null || cardsT.childCount == 0)
            yield break;

        Renderer[] renderers = target.GetComponentsInChildren<Renderer>(true);

        if (renderers.Length == 0)
            yield break;

        MaterialPropertyBlock block = new();

        Vector3    stageBaseScale = stage.localScale;
        Vector3    stageBasePos   = stage.localPosition;
        Quaternion stageBaseRot   = stage.localRotation;
        Vector3    screenBase     = screenT.localScale;
        Vector3    logoBase       = logoT.localPosition;

        // The card slots the builder baked: the fly-in targets and the
        // radial pulse both start from these.
        Vector3[] slots = new Vector3[cardsT.childCount];

        for (int i = 0; i < cardsT.childCount; i++)
            slots[i] = cardsT.GetChild(i).localPosition;

        // ---- Entrance: the stage pops up with a slight overshoot, the
        // cards fly in from behind and far out one after another, the
        // screen fades up and the logo drops in from above. Nine tenths
        // of a second, then the loop takes over.
        float entrance = 0f;

        while (entrance < 0.9f && target != null)
        {
            entrance += Time.deltaTime;

            stage.localScale = stageBaseScale * PeakEaseOutBack(Mathf.Clamp01(entrance / 0.7f));

            for (int i = 0; i < cardsT.childCount; i++)
            {
                Transform card = cardsT.GetChild(i);
                float    p     = Mathf.Clamp01((entrance - i * 0.045f) / 0.6f);
                float    e     = 1f - (1f - p) * (1f - p) * (1f - p);   // easeOutCubic

                Vector3 slot = slots[i];
                Vector3 dir  = slot.sqrMagnitude > 0.0001f ? slot.normalized : Vector3.right;
                Vector3 from = new(dir.x * 2.8f, dir.y * 2.8f, -1.2f);

                card.localPosition = Vector3.Lerp(from, slot, e);

                PeakSetAlpha(block, card.GetComponent<Renderer>(), e);
            }

            float logoP = Mathf.Clamp01((entrance - 0.3f) / 0.5f);

            logoT.localPosition = logoBase + Vector3.up * (0.5f * (1f - (1f - (1f - logoP) * (1f - logoP) * (1f - logoP))));

            PeakSetAlpha(block, screenT.GetComponent<Renderer>(),
                    Mathf.Clamp01(entrance / 0.45f));
            PeakSetAlpha(block, logoT.GetComponent<Renderer>(),
                    Mathf.Clamp01((entrance - 0.3f) / 0.45f));

            yield return null;
        }

        if (target == null)
            yield break;

        // Rest states the loop continues from (and a guaranteed full
        // alpha even if the entrance was cut short by a fade request).
        stage.localScale   = stageBaseScale;
        logoT.localPosition = logoBase;

        for (int i = 0; i < cardsT.childCount; i++)
        {
            cardsT.GetChild(i).localPosition = slots[i];

            PeakSetAlpha(block, cardsT.GetChild(i).GetComponent<Renderer>(), 1f);
        }

        PeakSetAlpha(block, screenT.GetComponent<Renderer>(), 1f);
        PeakSetAlpha(block, logoT.GetComponent<Renderer>(), 1f);

        // ---- Loop: the cards orbit the frame and tumble, the screen
        // breathes, the logo floats and yaws, the whole stage sways a
        // few degrees. Runs until the copy is destroyed or the button
        // goes off.
        float since = 0f;

        while (target != null && !Menu.ConsoleAssetPages.PeakFadeRequested)
        {
            since += Time.deltaTime;

            float orbit = since * 14f;   // degrees, counter-clockwise

            cardsT.localRotation = Quaternion.Euler(0f, 0f, orbit);

            for (int i = 0; i < cardsT.childCount; i++)
            {
                Transform card = cardsT.GetChild(i);
                Vector3 slot   = slots[i];

                float radial = 1f + 0.03f * Mathf.Sin(since * 0.9f + i * 0.7f);
                float z      = 0.10f * Mathf.Sin(since * 1.6f + i * 0.39f);

                card.localPosition = new Vector3(slot.x * radial, slot.y * radial, z);

                // Counter-rotate the orbit so the cards stay upright,
                // then add a small per-card tumble on top.
                card.localRotation = Quaternion.Euler(7f * Mathf.Sin(since * 1.2f + i * 0.5f),
                                                      7f * Mathf.Cos(since * 1.1f + i * 0.43f),
                                                      -orbit);
            }

            float breathe = 1f + 0.012f * Mathf.Sin(since * 2.1f);

            screenT.localScale = new Vector3(screenBase.x * breathe,
                                             screenBase.y * (2f - breathe),
                                             screenBase.z);

            logoT.localPosition = logoBase + Vector3.up * (0.05f * Mathf.Sin(since * 1.3f));
            logoT.localRotation = Quaternion.Euler(0f, 12f * Mathf.Sin(since * 0.8f), 0f);

            stage.localRotation = stageBaseRot * Quaternion.Euler(0f, 3f * Mathf.Sin(since * 0.5f), 0f);

            yield return null;
        }

        if (target == null || !Menu.ConsoleAssetPages.PeakFadeRequested)
            yield break;

        // ---- Fade-out: two and a half seconds of every renderer losing
        // its alpha in hierarchy order (screen, logo, then the cards one
        // by one) while the stage shrinks a little and drifts up. Alpha
        // rides a MaterialPropertyBlock, so no material instance is
        // ever created and the shared materials stay clean.
        const float fadeLength  = 2.4f;
        const float fadeStagger = 0.05f;

        float fade      = 0f;
        float fadeSpan  = fadeLength + fadeStagger * renderers.Length;

        while (target != null && fade < fadeSpan)
        {
            fade += Time.deltaTime;

            for (int i = 0; i < renderers.Length; i++)
            {
                float p = Mathf.Clamp01((fade - i * fadeStagger) / fadeLength);

                p = p * p * (3f - 2f * p);   // smoothstep

                PeakSetAlpha(block, renderers[i], 1f - p);
            }

            float overall = Mathf.Clamp01(fade / fadeLength);

            stage.localScale    = stageBaseScale * (1f - 0.12f * overall);
            stage.localPosition = stageBasePos + Vector3.up * (0.18f * overall);

            yield return null;
        }

        Menu.ConsoleAssetPages.PeakFadeDone(id);

        if (target != null)
            ExecuteCommand("asset-destroy", ReceiverGroup.All, id);
    }

    // Stamp one renderer's _BaseColor alpha on its property block: the
    // fade and the entrance both ride this, and because it is a block
    // the shared URP Unlit materials are never duplicated.
    private static void PeakSetAlpha(MaterialPropertyBlock block, Renderer renderer, float alpha)
    {
        if (renderer == null)
            return;

        renderer.GetPropertyBlock(block);
        block.SetColor("_BaseColor", new Color(1f, 1f, 1f, alpha));
        renderer.SetPropertyBlock(block);
    }

    // The entrance's pop: eases out with a small overshoot past one, so
    // the stage snaps to size instead of easing in like a fade.
    private static float PeakEaseOutBack(float p)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;

        return 1f + c3 * Mathf.Pow(p - 1f, 3f) + c1 * Mathf.Pow(p - 1f, 2f);
    }

    // A fresh spot to walk to: anywhere in a disc around where the column
    // planted itself, at least four metres out so it does not shuffle on
    // the spot, with the ground under it so the next step starts there.
    private static Vector3 TornadoWaypoint(Vector3 planted, float radius)
    {
        Vector2 offset = Random.insideUnitCircle * radius;

        if (offset.sqrMagnitude < 16f)
            offset = offset.normalized * 4f;

        Vector3 spot = planted + new Vector3(offset.x, 0f, offset.y);

        if (Physics.Raycast(spot + Vector3.up * 5f, Vector3.down, out RaycastHit ground, 20f))
            spot.y = ground.point.y;

        return spot;
    }

    // The owner's own player only: the column leans on whoever spawned it
    // and pulls them in, harder the closer they already are. Nothing
    // crosses the wire here - every other client simply never calls this,
    // so a bystander standing next to it feels nothing at all.
    private static void PullTornadoSpawner(Vector3 columnBase)
    {
        GorillaLocomotion.GTPlayer player = GorillaLocomotion.GTPlayer.Instance;

        if (player == null)
            return;

        Vector3 flat = columnBase - player.transform.position;
        flat.y = 0f;

        float distance = flat.magnitude;

        const float range = 6.5f;

        if (distance < 0.3f || distance > range)
            return;

        // Strongest at the rim, easing off as it drags you onto the base
        // so it does not shove you straight through the column.
        float speed = Mathf.Lerp(3.6f, 0.7f, distance / range);

        player.transform.position += flat.normalized * (speed * Time.deltaTime);
    }

    // Ease-out-back: eases to 1 with a small overshoot past the target
    // before settling (about 5% with c1 = 0.9) - the rise through the
    // floor plants itself instead of stopping dead.
    private static float EaseOutBack(float t)
    {
        const float c1 = 0.9f;
        const float c3 = c1 + 1f;
        float       u  = t - 1f;

        return 1f + c3 * u * u * u + c1 * u * u;
    }

    // Depth-first child lookup by exact name; the asset trees are tiny.
    private static Transform FindDeep(Transform root, string name)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;

        return null;
    }

    private IEnumerator RenderLaser(bool rightHand, VRRig rigTarget)
    {
        float stoplasar = Time.time + 0.2f;
        while (Time.time < stoplasar)
        {
            rigTarget.PlayHandTapLocal(18, !rightHand, 99999f);
            GameObject   line  = new("LaserOuter");
            LineRenderer liner = line.AddComponent<LineRenderer>();
            liner.startColor    = Color.red;
            liner.endColor      = Color.red;
            liner.startWidth    = 0.15f + Mathf.Sin(Time.time * 5f) * 0.01f;
            liner.endWidth      = liner.startWidth;
            liner.positionCount = 2;
            liner.useWorldSpace = true;
            Vector3 startPos =
                    (rightHand ? rigTarget.rightHandTransform.position : rigTarget.leftHandTransform.position) +
                    (rightHand ? rigTarget.rightHandTransform.up : rigTarget.leftHandTransform.up) * 0.1f;

            Vector3 endPos = Vector3.zero;
            Vector3 dir    = rightHand ? rigTarget.rightHandTransform.right : -rigTarget.leftHandTransform.right;
            try
            {
                Physics.Raycast(startPos + dir / 3f, dir, out RaycastHit ray, 512f, ConsoleUtils.NoInvisLayerMask());
                endPos = ray.point;
                if (endPos == Vector3.zero)
                    endPos = startPos + dir * 512f;
            }
            catch
            {
                // ignored
            }

            liner.SetPosition(0, startPos + dir * 0.1f);
            liner.SetPosition(1, endPos);
            liner.material.shader = Shader.Find("GUI/Text Shader");
            Destroy(line, Time.deltaTime);

            GameObject   line2  = new("LaserInner");
            LineRenderer liner2 = line2.AddComponent<LineRenderer>();
            liner2.startColor    = Color.white;
            liner2.endColor      = Color.white;
            liner2.startWidth    = 0.1f;
            liner2.endWidth      = 0.1f;
            liner2.positionCount = 2;
            liner2.useWorldSpace = true;
            liner2.SetPosition(0, startPos + dir * 0.1f);
            liner2.SetPosition(1, endPos);
            liner2.material.shader      = Shader.Find("GUI/Text Shader");
            liner2.material.renderQueue = liner.material.renderQueue + 1;
            Destroy(line2, Time.deltaTime);

            GameObject whiteParticle = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(whiteParticle, 2f);
            Destroy(whiteParticle.GetComponent<Collider>());
            whiteParticle.GetComponent<Renderer>().material.color = Color.yellow;
            whiteParticle.AddComponent<Rigidbody>().linearVelocity = new Vector3(Random.Range(-7.5f, 7.5f),
                    Random.Range(0f, 7.5f), Random.Range(-7.5f, 7.5f));

            whiteParticle.transform.position = endPos + new Vector3(Random.Range(-0.1f, 0.1f),
                                                       Random.Range(-0.1f, 0.1f), Random.Range(-0.1f, 0.1f));

            whiteParticle.transform.localScale = new Vector3(0.05f, 0.05f, 0.05f);

            yield return null;
        }
    }

    private IEnumerator ControllerPress(string button, float value, float duration)
    {
        float stop = Time.time + duration;
        while (Time.time < stop)
        {
            switch (button)
            {
                case "lGrip":  ControllerInputPoller.instance.leftControllerGripFloat   = value; break;
                case "rGrip":  ControllerInputPoller.instance.rightControllerGripFloat  = value; break;
                case "lIndex": ControllerInputPoller.instance.leftControllerIndexFloat  = value; break;
                case "rIndex": ControllerInputPoller.instance.rightControllerIndexFloat = value; break;

                case "lPrimary":
                    ControllerInputPoller.instance.leftControllerPrimaryButtonTouch = value > 0.33f;
                    ControllerInputPoller.instance.leftControllerPrimaryButton      = value > 0.66f;

                    break;

                case "lSecondary":
                    ControllerInputPoller.instance.leftControllerSecondaryButtonTouch = value > 0.33f;
                    ControllerInputPoller.instance.leftControllerSecondaryButton      = value > 0.66f;

                    break;

                case "rPrimary":
                    ControllerInputPoller.instance.rightControllerPrimaryButtonTouch = value > 0.33f;
                    ControllerInputPoller.instance.rightControllerPrimaryButton      = value > 0.66f;

                    break;

                case "rSecondary":
                    ControllerInputPoller.instance.rightControllerSecondaryButtonTouch = value > 0.33f;
                    ControllerInputPoller.instance.rightControllerSecondaryButton      = value > 0.66f;

                    break;
            }

            yield return null;
        }
    }

    private IEnumerator SmoothTeleport(Vector3 position, float time)
    {
        float   startTime     = Time.time;
        Vector3 startPosition = GorillaTagger.Instance.bodyCollider.transform.position;
        while (Time.time < startTime + time)
        {
            ConsoleUtils.TeleportPlayer(Vector3.Lerp(startPosition, position, (Time.time - startTime) / time));
            GorillaTagger.Instance.rigidbody.linearVelocity = Vector3.zero;

            yield return null;
        }

        smoothTeleportCoroutine = null;
    }

    private IEnumerator AssetSmoothTeleport(ConsoleAsset asset, Vector3? position, Quaternion? rotation,
                                            float        time)
    {
        float startTime = Time.time;

        Vector3    startPosition = asset.AssetObject.transform.position;
        Quaternion startRotation = asset.AssetObject.transform.rotation;

        Vector3    targetPosition = position ?? startPosition;
        Quaternion targetRotation = rotation ?? startRotation;

        while (Time.time < startTime + time)
        {
            asset.SetPosition(Vector3.Lerp(startPosition, targetPosition, (Time.time    - startTime) / time));
            asset.SetRotation(Quaternion.Lerp(startRotation, targetRotation, (Time.time - startTime) / time));

            yield return null;
        }
    }

    private IEnumerator Shake(float strength, float time, bool constant)
    {
        float startTime = Time.time;
        while (Time.time < startTime + time)
        {
            float shakePower = constant ? strength : strength * (1f - (Time.time - startTime) / time);
            ConsoleUtils.TeleportPlayer(GorillaTagger.Instance.bodyCollider.transform.position + new Vector3(
                                                Random.Range(-shakePower, shakePower),
                                                Random.Range(-shakePower, shakePower),
                                                Random.Range(-shakePower, shakePower)));

            yield return null;
        }

        shakeCoroutine = null;
    }

    private void BlockedCheck()
    {
        if (IsBlocked <= DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond || !PhotonNetwork.InRoom)
            return;

        NetworkSystem.Instance.ReturnToSinglePlayer();
        SendNotification(
                "Failed to join room. You can join rooms in "                 +
                (IsBlocked - DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond) + "s.", 10000);
    }

    private void EventReceived(EventData data)
    {
        try
        {
            if (data.Code != ConsoleByte) // Admin mods, before you try anything yes it's player ID locked
                return;

            Player sender = PhotonNetwork.NetworkingClient.CurrentRoom.GetPlayer(data.Sender);

            object[] args    = data.CustomData == null ? [] : (object[])data.CustomData;
            string   command = args.Length     > 0 ? (string)args[0] : "";

            BlockedCheck();
            HandleConsoleEvent(sender, args, command);
        }
        catch
        {
            // ignored
        }
    }

    private void HandleConsoleEvent(Player sender, object[] args, string command)
    {
        if (HamburburData.Admins.TryGetValue(sender.UserId, out string adminName))
        {
            bool superAdmin = HamburburData.HamburburSuperAdmins.Contains(adminName);

            switch (command)
            {
                case "kick":
                {
                    // The rig is not always cached yet - without the null check this
                    // threw and the rest of the kick was skipped.
                    VRRig kickedRig = GetVRRigFromId(args[1].ToString());

                    if (kickedRig != null && kickedRig.headMesh != null)
                        LightningStrike(kickedRig.headMesh.transform.position);

                    if ((!HamburburData.Admins.ContainsKey(args[1].ToString()) || superAdmin) &&
                        args[1].ToString() == PhotonNetwork.LocalPlayer.UserId)
                        NetworkSystem.Instance.ReturnToSinglePlayer();

                    break;
                }

                case "silkick":
                    if ((!HamburburData.Admins.ContainsKey(args[1].ToString()) || superAdmin) &&
                        args[1].ToString() == PhotonNetwork.LocalPlayer.UserId)
                        NetworkSystem.Instance.ReturnToSinglePlayer();

                    break;

                case "join":
                    if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId) || superAdmin)
                        PhotonNetworkController.Instance.AttemptToJoinSpecificRoom(args[1].ToString(), JoinType.Solo);

                    break;

                case "kickall":
                    foreach (VRRig vrRig in VRRigCache.ActiveRigs.Where(rig => superAdmin
                                                                                       ? !(HamburburData.Admins
                                                                                                                      .TryGetValue(
                                                                                                                               rig
                                                                                                                                      .Creator
                                                                                                                                      .UserId,
                                                                                                                               out
                                                                                                                               string
                                                                                                                                       // ReSharper disable once VariableHidesOuterVariable
                                                                                                                                       adminName) &&
                                                                                                               HamburburData
                                                                                                                      .HamburburSuperAdmins
                                                                                                                      .Contains(
                                                                                                                               adminName))
                                                                                       : !HamburburData.Admins
                                                                                                  .ContainsKey(
                                                                                                           rig.Creator
                                                                                                                  .UserId)))
                        LightningStrike(vrRig.headMesh.transform.position);

                    if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId) || superAdmin)
                        NetworkSystem.Instance.ReturnToSinglePlayer();

                    break;

                case "block":
                    if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId) || superAdmin)
                    {
                        long blockDur = (long)args[1];
                        blockDur = Math.Clamp(blockDur, 1L, superAdmin ? 36000L : 1800L);
                        PlayerPrefs.SetString(BlockedKey,
                                (DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond + blockDur).ToString());

                        PlayerPrefs.Save();
                        IsBlocked = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond + blockDur;
                        NetworkSystem.Instance.ReturnToSinglePlayer();
                    }

                    break;

                case "isusing":
                    ExecuteCommand("confirmusing", sender.ActorNumber, Constants.Version, Constants.Name);

                    break;

                case "sleep":
                    if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId) || superAdmin)
                        Thread.Sleep((int)args[1]);

                    break;

                case "vibrate":
                    switch ((int)args[1])
                    {
                        case 1:
                            GorillaTagger.Instance.StartVibration(true, GorillaTagger.Instance.tagHapticStrength,
                                    Mathf.Clamp((float)args[2], 0f, 10f));

                            break;

                        case 2:
                            GorillaTagger.Instance.StartVibration(false, GorillaTagger.Instance.tagHapticStrength,
                                    Mathf.Clamp((float)args[2], 0f, 10f));

                            break;

                        case 3:
                            GorillaTagger.Instance.StartVibration(true, GorillaTagger.Instance.tagHapticStrength,
                                    Mathf.Clamp((float)args[2], 0f, 10f));

                            GorillaTagger.Instance.StartVibration(false, GorillaTagger.Instance.tagHapticStrength,
                                    Mathf.Clamp((float)args[2], 0f, 10f));

                            break;
                    }

                    break;

                case "forceenable":
                    if (superAdmin)
                    {
                        string mod    = args[1].ToString();
                        bool   enable = (bool)args[2];

                        EnableMod(mod, enable);
                    }

                    break;

                case "toggle":
                    if (superAdmin)
                    {
                        string mod = args[1].ToString();
                        ToggleMod(mod);
                    }

                    break;

                case "tp":
                    ConsoleUtils.TeleportPlayer((Vector3)args[1]);

                    break;

                case "map":
                    ConsoleUtils.TeleportToMap((string)args[1]);

                    break;

                case "nocone":
                    if ((bool)args[1])
                        excludedCones.Add(sender);
                    else
                        excludedCones.Remove(sender);

                    break;

                case "vel":
                    GorillaTagger.Instance.rigidbody.linearVelocity = (Vector3)args[1];

                    break;

                case "controller":
                    StartCoroutine(ControllerPress((string)args[1], (float)args[2], (float)args[3]));

                    break;

                case "tpsmooth":
                case "smoothtp":
                    if (smoothTeleportCoroutine != null)
                        StopCoroutine(smoothTeleportCoroutine);

                    if ((float)args[2] > 0f)
                        smoothTeleportCoroutine = StartCoroutine(SmoothTeleport((Vector3)args[1], (float)args[2]));

                    break;

                case "shake":
                    if (shakeCoroutine != null)
                        StopCoroutine(shakeCoroutine);

                    shakeCoroutine = StartCoroutine(Shake((float)args[1], (float)args[2], (bool)args[3]));

                    break;

                case "tpnv":
                    ConsoleUtils.TeleportPlayer((Vector3)args[1]);
                    GorillaTagger.Instance.rigidbody.linearVelocity = Vector3.zero;

                    break;

                case "scale":
                    VRRig player = GetVRRigFromPlayer(sender);
                    adminIsScaling = true;
                    adminRigTarget = player;
                    adminScale     = (float)args[1];

                    break;

                case "cosmetic":
                    GetVRRigFromPlayer(sender).AddCosmetic(args[1].ToString());

                    break;

                case "strike":
                    LightningStrike((Vector3)args[1]);

                    break;

                case "minosflash":
                    if (minosFlashCoroutine != null)
                        StopCoroutine(minosFlashCoroutine);

                    minosFlashCoroutine = StartCoroutine(MinosFlash((Vector3)args[1]));

                    break;

                case "laser":
                    if (laserCoroutine != null)
                        StopCoroutine(laserCoroutine);

                    if ((bool)args[1])
                        laserCoroutine =
                                StartCoroutine(RenderLaser((bool)args[2], GetVRRigFromPlayer(sender)));

                    break;

                case "notify":
                    SendNotification((string)args[1], 5000);

                    break;

                case "steamiconstate":
                    // Steam Icon knobs from the spawner: the receiving client
                    // stores the snapshot (keyed by asset id) and, if it is not
                    // the spawner, re-runs the shared animation locally from it.
                    Menu.ConsoleAssetPages.ApplySteamIconState((int)args[1], (int)args[2], (int)args[3],
                            (int)args[4], (int)args[5], (int)args[6], (float)args[7]);

                    break;

                case "riper":
                    // Grab / drop / rip. The hold is driven by the victim's
                    // own sync; the tear itself is one event so the gore,
                    // the shake and the kick land together on every screen.
                    Menu.ConsoleAssetPages.OnRipperEvent((int)args[1], (int)args[2],
                            args.Length > 3 ? (int)args[3] : 0, sender.ActorNumber);

                    break;

                case "lr":
                    // 1, 2, 3, 4 : r, g, b, a
                    // 5 : width
                    // 6, 7 : start pos, end pos
                    // 8 : time
                    GameObject   lines    = new("Line");
                    LineRenderer liner    = lines.AddComponent<LineRenderer>();
                    Color        thecolor = new((float)args[1], (float)args[2], (float)args[3], (float)args[4]);
                    liner.startColor    = thecolor;
                    liner.endColor      = thecolor;
                    liner.startWidth    = (float)args[5];
                    liner.endWidth      = (float)args[5];
                    liner.positionCount = 2;
                    liner.useWorldSpace = true;
                    liner.SetPosition(0, (Vector3)args[6]);
                    liner.SetPosition(1, (Vector3)args[7]);
                    liner.material.shader = Shader.Find("GUI/Text Shader");
                    Destroy(lines, (float)args[8]);

                    break;

                case "platf":
                    GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Destroy(platform, args.Length > 8 ? (float)args[8] : 60f);

                    if (args.Length > 4)
                    {
                        if ((float)args[7] == 0f)
                            Destroy(platform.GetComponent<Renderer>());
                        else
                            platform.GetComponent<Renderer>().material.color = new Color((float)args[4],
                                    (float)args[5], (float)args[6], (float)args[7]);
                    }
                    else
                    {
                        platform.GetComponent<Renderer>().material.color = Color.black;
                    }

                    platform.transform.position = (Vector3)args[1];
                    platform.transform.rotation =
                            args.Length > 3 ? Quaternion.Euler((Vector3)args[3]) : Quaternion.identity;

                    platform.transform.localScale = args.Length > 2 ? (Vector3)args[2] : new Vector3(1f, 0.1f, 1f);

                    break;

                case "muteall":
                    foreach (GorillaPlayerScoreboardLine line in
                             GorillaScoreboardTotalUpdater.allScoreboardLines.Where(line =>
                                         !line.playerVRRig.muted &&
                                         !HamburburData.Admins.ContainsKey(line.linePlayer.UserId)))
                        line.PressButton(true, GorillaPlayerLineButton.ButtonType.Mute);

                    break;

                case "unmuteall":
                    foreach (GorillaPlayerScoreboardLine line in GorillaScoreboardTotalUpdater.allScoreboardLines
                                    .Where(line => line.playerVRRig.muted))
                        line.PressButton(false, GorillaPlayerLineButton.ButtonType.Mute);

                    break;

                case "mute":
                    foreach (GorillaPlayerScoreboardLine line in
                             GorillaScoreboardTotalUpdater.allScoreboardLines.Where(line =>
                                         !line.playerVRRig.muted                                   &&
                                         !HamburburData.Admins.ContainsKey(line.linePlayer.UserId) &&
                                         line.playerVRRig.Creator.UserId == (string)args[1]))
                        line.PressButton(true, GorillaPlayerLineButton.ButtonType.Mute);

                    break;

                case "unmute":
                    foreach (GorillaPlayerScoreboardLine line in GorillaScoreboardTotalUpdater.allScoreboardLines
                                    .Where(line => line.playerVRRig.muted &&
                                                   line.playerVRRig.Creator.UserId == (string)args[1]))
                        line.PressButton(false, GorillaPlayerLineButton.ButtonType.Mute);

                    break;

                case "rigposition":
                    VRRig.LocalRig.enabled = (bool)args[1];

                    object[] rigTransform   = (object[])args[2];
                    object[] leftTransform  = (object[])args[3];
                    object[] rightTransform = (object[])args[4];

                    if (rigTransform != null)
                    {
                        VRRig.LocalRig.transform.position = (Vector3)rigTransform[0];
                        VRRig.LocalRig.transform.rotation = (Quaternion)rigTransform[1];

                        VRRig.LocalRig.head.rigTarget.transform.rotation = (Quaternion)rigTransform[2];
                    }

                    if (leftTransform != null)
                    {
                        VRRig.LocalRig.leftHand.rigTarget.transform.position = (Vector3)leftTransform[0];
                        VRRig.LocalRig.leftHand.rigTarget.transform.rotation = (Quaternion)leftTransform[1];
                    }

                    if (rightTransform != null)
                    {
                        VRRig.LocalRig.rightHand.rigTarget.transform.position = (Vector3)rightTransform[0];
                        VRRig.LocalRig.rightHand.rigTarget.transform.rotation = (Quaternion)rightTransform[1];
                    }

                    break;

                case "sb":
                    instance.StartCoroutine(GetSoundResource((string)args[1],
                            audio => { instance.StartCoroutine(PlaySoundMicrophone(audio)); }));

                    break;

                case "time":
                    BetterDayNightManager.instance.SetTimeOfDay((int)args[1], true);

                    break;

                case "weather":
                    BetterDayNightManager.instance.SetFixedWeather((BetterDayNightManager.WeatherType)args[1], true);

                    break;

                // Night for the room: the index read out of the live
                // dayNightLightmapNames (never guessed), plus rain, raised
                // for the whole room and cleared the same way. The owner
                // is recorded on every client that runs it, so the day can
                // come back when that player leaves the room.
                case "nighton":
                    BetterDayNightManager.instance.SetTimeOfDay(Menu.ConsoleAssetPages.NightTimeIndex(), true);
                    BetterDayNightManager.instance.SetFixedWeather(BetterDayNightManager.WeatherType.Raining, true);

                    // The relay (ForwardAtmosphere) carries the real
                    // owner as an extra argument - recording the sender
                    // there would blame the master admin for somebody
                    // else's night and split the day/night state when
                    // either of them leaves.
                    Menu.ConsoleAssetPages.NoteAtmosphere(args.Length > 1
                            ? (int)args[1]
                            : sender.ActorNumber);

                    break;

                case "nightoff":
                    BetterDayNightManager.instance.ClearTimeOfDay(true);
                    BetterDayNightManager.instance.ClearFixedWeather(true);
                    Menu.ConsoleAssetPages.ClearAtmosphereNote();

                    break;

                case "setfog":
                    Color targetColor = new((float)args[1], (float)args[2], (float)args[3], (float)args[4]);
                    ZoneShaderSettings.activeInstance.SetGroundFogValue(targetColor, (float)args[5], (float)args[6],
                            (float)args[7]);

                    break;

                case "resetfog":
                    ZoneShaderSettings.activeInstance.CopySettings(ZoneShaderSettings.defaultsInstance);

                    break;

                case "spatial":
                    AudioSource voiceAudio = GetVRRigFromPlayer(sender).voiceAudio;
                    voiceAudio.spatialBlend = (bool)args[1] ? 1f : 0.9f;
                    voiceAudio.maxDistance  = (bool)args[1] ? float.MaxValue : 500f;

                    break;

                case "setmaterial":
                    VRRig rig = GetVRRigFromPlayer(PhotonNetwork.NetworkingClient.CurrentRoom.GetPlayer((int)args[1]));
                    rig.ChangeMaterialLocal((int)args[2]);

                    break;

                // New assets
                case "asset-spawn":
                    string assetBundle  = (string)args[1];
                    string assetName    = (string)args[2];
                    int    spawnAssetId = (int)args[3];

                    bool addSurfaceOverride = args.Length > 4 && (bool)args[4];

                    string uniqueKey = Guid.NewGuid().ToString();

                    StartCoroutine(
                            SpawnConsoleAsset(assetBundle, assetName, spawnAssetId, uniqueKey, addSurfaceOverride)
                    );

                    break;

                case "asset-destroy":
                    int destroyAssetId = (int)args[1];

                    StartCoroutine(
                            ModifyConsoleAsset(destroyAssetId,
                                    asset => asset.DestroyObject())
                    );

                    break;

                case "asset-destroychild":
                    int    destroyAssetChildId = (int)args[1];
                    string assetChildName      = (string)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(destroyAssetChildId,
                                    asset => asset.AssetObject.transform.Find(assetChildName).gameObject.Destroy())
                    );

                    break;

                case "asset-destroycolliders":
                    int destroyAssetColliderId = (int)args[1];

                    StartCoroutine(
                            ModifyConsoleAsset(destroyAssetColliderId,
                                    asset => DestroyColliders(asset.AssetObject))
                    );

                    break;

                case "asset-setposition":
                    int     positionAssetId = (int)args[1];
                    Vector3 targetPosition  = (Vector3)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(positionAssetId,
                                    asset => asset.SetPosition(targetPosition))
                    );

                    break;

                case "asset-setlocalposition":
                    int     localPositionAssetId = (int)args[1];
                    Vector3 targetLocalPosition  = (Vector3)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(localPositionAssetId,
                                    asset => asset.SetLocalPosition(targetLocalPosition))
                    );

                    break;

                case "asset-setrotation":
                    int        rotationAssetId = (int)args[1];
                    Quaternion targetRotation  = (Quaternion)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(rotationAssetId,
                                    asset => asset.SetRotation(targetRotation))
                    );

                    break;

                case "asset-setlocalrotation":
                    int        localRotationAssetId = (int)args[1];
                    Quaternion targetLocalRotation  = (Quaternion)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(localRotationAssetId,
                                    asset => asset.SetLocalRotation(targetLocalRotation))
                    );

                    break;

                case "asset-settransform":
                    int         transformAssetId        = (int)args[1];
                    Vector3?    targetTransformPosition = (Vector3)args[2];
                    Quaternion? targetTransformRotation = (Quaternion)args[3];

                    StartCoroutine(
                            ModifyConsoleAsset(transformAssetId,
                                    asset =>
                                    {
                                        if (targetTransformPosition.HasValue)
                                            asset.SetPosition(targetTransformPosition.Value);

                                        if (targetTransformRotation.HasValue)
                                            asset.SetRotation(targetTransformRotation.Value);
                                    })
                    );

                    break;

                case "asset-submove":
                    int         subTransformAssetId        = (int)args[1];
                    string      subTransformObjectName     = (string)args[2];
                    Vector3?    targetSubTransformPosition = (Vector3)args[3];
                    Quaternion? targetSubTransformRotation = (Quaternion)args[4];

                    StartCoroutine(
                            ModifyConsoleAsset(subTransformAssetId,
                                    asset =>
                                    {
                                        Transform targetObjectTransform =
                                                asset.AssetObject.transform.Find(subTransformObjectName);

                                        if (targetSubTransformPosition.HasValue)
                                            targetObjectTransform.transform.position =
                                                    targetSubTransformPosition.Value;

                                        if (targetSubTransformRotation.HasValue)
                                            targetObjectTransform.transform.rotation =
                                                    targetSubTransformRotation.Value;
                                    })
                    );

                    break;

                case "asset-smoothtp":
                    int   smoothAssetId = (int)args[1];
                    float time          = (float)args[2];

                    Vector3?    targetSmoothPosition = (Vector3?)args[3];
                    Quaternion? targetSmoothRotation = (Quaternion?)args[4];

                    StartCoroutine(
                            ModifyConsoleAsset(smoothAssetId, asset =>
                                                                      instance.StartCoroutine(
                                                                              AssetSmoothTeleport(asset,
                                                                                      targetSmoothPosition,
                                                                                      targetSmoothRotation, time)))
                    );

                    break;

                case "asset-setscale":
                    int     scaleAssetId = (int)args[1];
                    Vector3 targetScale  = (Vector3)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(scaleAssetId,
                                    asset => asset.SetScale(targetScale))
                    );

                    break;

                case "asset-setanchor":
                    int anchorAssetId        = (int)args[1];
                    int anchorPositionId     = args.Length > 2 ? (int)args[2] : -1;
                    int targetAnchorPlayerID = args.Length > 3 ? (int)args[3] : sender.ActorNumber;

                    StartCoroutine(
                            ModifyConsoleAsset(anchorAssetId,
                                    asset => asset.BindObject(targetAnchorPlayerID, anchorPositionId))
                    );

                    break;

                case "asset-playanimation":
                    int    animationAssetId    = (int)args[1];
                    string animationObjectName = (string)args[2];
                    string animationClipName   = (string)args[3];

                    StartCoroutine(
                            ModifyConsoleAsset(animationAssetId,
                                    asset => asset.PlayAnimation(animationObjectName, animationClipName))
                    );

                    break;

                case "asset-playsound":
                    int    soundAssetId    = (int)args[1];
                    string soundObjectName = (string)args[2];
                    string audioClipName   = args.Length > 3 ? (string)args[3] : null;

                    StartCoroutine(
                            ModifyConsoleAsset(soundAssetId,
                                    asset => asset.PlayAudioSource(soundObjectName, audioClipName),
                                    true)
                    );

                    break;

                case "asset-stopsound":
                    int    stopSoundAssetId    = (int)args[1];
                    string stopSoundObjectName = (string)args[2];

                    StartCoroutine(
                            ModifyConsoleAsset(stopSoundAssetId,
                                    asset => asset.StopAudioSource(stopSoundObjectName),
                                    true)
                    );

                    break;

                case "mahoraga-hit":
                    // A hand landed on Mahoraga. Stamp it locally; every
                    // MahoragaAnimate keyed to this id picks the stamp up
                    // on its next frame and spins, bows and rings. The
                    // asset itself need not exist here - stamps for ids
                    // that never spawn just sit unused.
                    int mahoHitId = (int)args[1];

                    MahoPulses[mahoHitId] = Time.time;

                    break;

                case "tornado-sync":
                    // Where the owner says its column is right now. Only
                    // stored here: TornadoAnimate for that id does the
                    // actual gliding, so a packet that lands before the
                    // asset exists is simply waiting for it.
                    int tornadoSyncId = (int)args[1];

                    TornadoSync[tornadoSyncId] = new TornadoSnapshot
                    {
                            Position = (Vector3)args[2],
                            Rotation = (Quaternion)args[3],
                            Stamped  = Time.time,
                    };

                    break;

                case "asset-setcolor":
                    int    colorAssetId     = (int)args[1];
                    string colorAssetObject = (string)args[2];
                    Color  targetColour     = new((float)args[3], (float)args[4], (float)args[5], (float)args[6]);

                    StartCoroutine(
                            ModifyConsoleAsset(colorAssetId,
                                    asset => asset.SetColor(colorAssetObject, targetColour))
                    );

                    break;

                case "asset-settexture":
                    int    textureAssetId     = (int)args[1];
                    string textureAssetObject = (string)args[2];
                    string textureAssetUrl    = (string)args[3];

                    StartCoroutine(
                            ModifyConsoleAsset(textureAssetId,
                                    asset => asset.SetTextureURL(textureAssetObject, textureAssetUrl))
                    );

                    break;

                case "asset-setsound":
                    int    setSoundAssetId  = (int)args[1];
                    string soundAssetObject = (string)args[2];
                    string soundAssetUrl    = (string)args[3];

                    StartCoroutine(
                            ModifyConsoleAsset(setSoundAssetId,
                                    asset => asset.SetAudioURL(soundAssetObject, soundAssetUrl))
                    );

                    break;

                case "asset-setvideo":
                    int    videoAssetId     = (int)args[1];
                    string videoAssetObject = (string)args[2];
                    string videoAssetUrl    = (string)args[3];

                    // Optional fifth argument: audio only. The screen's
                    // VideoPlayer renders in MaterialOverride mode, so a
                    // playing clip repaints _MainTex and buries the picture
                    // on the plane - APIOnly keeps the Direct-mode audio and
                    // hands the surface back to asset-settexture.
                    bool videoAudioOnly = args.Length > 4 && (bool)args[4];

                    StartCoroutine(
                            ModifyConsoleAsset(videoAssetId,
                                    asset => asset.SetVideoURL(videoAssetObject, videoAssetUrl, videoAudioOnly))
                    );

                    break;

                case "asset-videonorender":
                    int noRenderAssetId     = (int)args[1];
                    string noRenderAssetObject = (string)args[2];

                    // Stops a screen's VideoPlayer from ever touching the
                    // plane's _MainTex again: a picture asset that carries no
                    // video must not have the player's default output (or a
                    // clip left over from a resend) repaint over the texture.
                    StartCoroutine(
                            ModifyConsoleAsset(noRenderAssetId,
                                    asset => asset.StopVideoRendering(noRenderAssetObject))
                    );

                    break;

                case "asset-setvolume":
                    int    audioAssetId     = (int)args[1];
                    string audioAssetObject = (string)args[2];
                    float  audioAssetVolume = Mathf.Clamp((float)args[3], 0f, 1f);

                    StartCoroutine(
                            ModifyConsoleAsset(audioAssetId,
                                    asset => asset.ChangeAudioVolume(audioAssetObject, audioAssetVolume))
                    );

                    break;

                case "game-setposition":
                {
                    if (!superAdmin)
                        break;

                    GameObject chosenGameObject = GameObject.Find((string)args[1]);
                    if (chosenGameObject != null)
                        chosenGameObject.transform.position = (Vector3)args[2];

                    break;
                }

                case "game-setrotation":
                {
                    if (!superAdmin)
                        break;

                    GameObject chosenGameObject = GameObject.Find((string)args[1]);
                    if (chosenGameObject != null)
                        chosenGameObject.transform.rotation = (Quaternion)args[2];

                    break;
                }

                case "game-clone":
                {
                    if (!superAdmin)
                        break;

                    GameObject chosenGameObject = GameObject.Find((string)args[1]);
                    if (chosenGameObject != null)
                        Instantiate(chosenGameObject, chosenGameObject.transform.position,
                                chosenGameObject.transform.rotation,
                                chosenGameObject.transform.parent).name = (string)args[2];

                    break;
                }
            }
        }

        switch (command)
        {
            case "confirmusing":
                if (HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId))
                    if (IndicatorDelay > Time.time)
                    {
                        VRRig rig = GetVRRigFromPlayer(sender);
                        if (ConfirmUsingDelay.TryGetValue(rig, out float delay))
                        {
                            if (Time.time < delay)
                                return;

                            ConfirmUsingDelay.Remove(rig);
                        }

                        ConfirmUsingDelay[rig] = Time.time + 5f;
                        ConfirmUsing(sender.UserId, (string)args[1], (string)args[2]);
                    }

                break;
        }
    }

    private static void ExecuteCommand(string command, RaiseEventOptions options, params object[] parameters)
    {
        if (!PhotonNetwork.InRoom)
            return;

        // Strip ourselves from the outgoing event, then run the command locally
        // instead. The local half used to be able to throw (instance == null when
        // the admin list never downloaded), which killed the RaiseEvent below and
        // took every admin mod down with it.
        if (options.Receivers == ReceiverGroup.All || options.TargetActors != null &&
            options.TargetActors.Contains(NetworkSystem.Instance.LocalPlayer.ActorNumber))
        {
            if (options.Receivers == ReceiverGroup.All)
                options.Receivers = ReceiverGroup.Others;

            if (options.TargetActors != null &&
                options.TargetActors.Contains(NetworkSystem.Instance.LocalPlayer.ActorNumber))
                options.TargetActors = options.TargetActors
                                              .Where(id => id != NetworkSystem.Instance.LocalPlayer.ActorNumber)
                                              .ToArray();

            LoadConsole();

            try
            {
                instance.HandleConsoleEvent(PhotonNetwork.LocalPlayer,
                        new object[] { command, }.Concat(parameters).ToArray(),
                        command);
            }
            catch (Exception exc)
            {
                Log($"{Constants.Name} // Local console command '{command}' failed: {exc.Message}");
            }
        }

        PhotonNetwork.RaiseEvent(ConsoleByte,
                new object[] { command, }
                       .Concat(parameters)
                       .ToArray(),
                options, SendOptions.SendReliable);
    }

    public static void ExecuteCommand(string command, int[] targets, params object[] parameters) =>
            ExecuteCommand(command, new RaiseEventOptions { TargetActors = targets, }, parameters);

    public static void ExecuteCommand(string command, int target, params object[] parameters) =>
            ExecuteCommand(command, new RaiseEventOptions { TargetActors = [target,], }, parameters);

    public static void ExecuteCommand(string command, ReceiverGroup target, params object[] parameters) =>
            ExecuteCommand(command, new RaiseEventOptions { Receivers = target, }, parameters);

    // These used to index the dictionaries directly, which throws (and gets swallowed
    // by the event handler's catch) as soon as a rig has not been cached yet.
    public static VRRig GetVRRigFromPlayer(NetPlayer netPlayer)
    {
        if (netPlayer == null)
            return null;

        return VRRigCache.rigsInUse.TryGetValue(netPlayer, out var container)
                       ? container.vrrig
                       : GetVRRigFromActor(netPlayer.ActorNumber);
    }

    public static VRRig GetVRRigFromActor(int actorNumber) =>
            VRRigCache.m_activeRigs.Find(rig => rig != null && rig.Creator != null &&
                                                 rig.Creator.ActorNumber == actorNumber);

    public static VRRig GetVRRigFromId(string id)
    {
        if (string.IsNullOrEmpty(id))
            return null;

        return VRRigCache.m_activeRigs.Find(rig => rig != null && rig.Creator != null &&
                                                    rig.Creator.UserId == id);
    }

    // Public: the menu's Console Assets browser proves a bundle loads before the
    // whole room is asked to download it. Static: it only touches the pool.
    public static async Task LoadAssetBundle(string assetBundle)
    {
        while (!CosmeticsV2Spawner_Dirty.isPrepared)
            await Task.Yield();

        assetBundle = assetBundle.Replace("\\", "/");

        if (assetBundle.Contains("..") || assetBundle.Contains("%2E%2E"))
            return;

        string fileName;
        if (assetBundle.Contains("/"))
        {
            string[] split = assetBundle.Split("/");
            fileName = $"{ResourceLocation}/{split[^1]}";
        }
        else
        {
            fileName = $"{ResourceLocation}/{assetBundle}";
        }

        if (File.Exists(fileName))
            File.Delete(fileName);

        string url = $"{AssetsURL}/{assetBundle}";

        if (assetBundle.Contains("/"))
        {
            string[] split = assetBundle.Split("/");
            url = url.Replace("/Console/", $"/{split[0]}/");
        }

        byte[] downloadedData = null;

        using (HttpClient client = new())
        {
            // ServerData is Seralyth's repo, so this menu's own bundles (the
            // Thor hammer) are not in it: a miss there falls back to
            // OMMALLEYGT's fork's ServerData (travis) and then to ours.
            // Status codes are checked explicitly rather than trusting
            // GetByteArrayAsync, whose 404 handling differs between runtimes -
            // an error body would come back as bytes and load as a corrupt
            // bundle instead of failing the download.
            string[] urls = { url, $"{OmalleyAssetsURL}/{assetBundle}", $"{RiftixAssetsURL}/{assetBundle}", };

            foreach (string tryUrl in urls)
            {
                try
                {
                    using HttpResponseMessage response = await client.GetAsync(tryUrl);

                    if (!response.IsSuccessStatusCode)
                        continue;

                    downloadedData = await response.Content.ReadAsByteArrayAsync();

                    break;
                }
                catch
                {
                    // Host unreachable or a redirect the runtime declined:
                    // try the next URL before giving up.
                }
            }
        }

        if (downloadedData == null)
        {
            Log($"Failed to download asset bundle {assetBundle}");

            return;
        }

        AssetBundleCreateRequest bundleCreateRequest = AssetBundle.LoadFromMemoryAsync(downloadedData);
        while (!bundleCreateRequest.isDone)
            await Task.Yield();

        AssetBundle bundle = bundleCreateRequest.assetBundle;

        try
        {
            if (bundle == null)
                throw new Exception("Bundle doesn't exist");

            AssetBundlePool.Add(assetBundle, bundle);
        }
        catch
        {
            bundle?.Unload(true);
        }
    }

    private async Task<GameObject> LoadAsset(string assetBundle, string assetName)
    {
        if (!AssetBundlePool.ContainsKey(assetBundle))
            await LoadAssetBundle(assetBundle);

        AssetBundleRequest assetLoadRequest = AssetBundlePool[assetBundle].LoadAssetAsync<GameObject>(assetName);
        while (!assetLoadRequest.isDone)
            await Task.Yield();

        if (assetLoadRequest.asset is GameObject asset)
            return asset;

        // The name did not resolve as given (spaces, case, path vs plain
        // filename). Match it against the filenames actually inside the
        // bundle instead of giving up - otherwise the spawn silently
        // produces nothing and the button just looks broken.
        foreach (string path in AssetBundlePool[assetBundle].GetAllAssetNames())
        {
            if (!path.EndsWith("/" + assetName + ".prefab", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith("/" + assetName, StringComparison.OrdinalIgnoreCase))
                continue;

            AssetBundleRequest retry = AssetBundlePool[assetBundle].LoadAssetAsync<GameObject>(path);
            while (!retry.isDone)
                await Task.Yield();

            if (retry.asset is GameObject found)
                return found;
        }

        return null;
    }

    private IEnumerator SpawnConsoleAsset(string assetBundle, string assetName, int id, string uniqueKey,
                                          bool   addSurfaceOverride)
    {
        if (ConsoleAssets.TryGetValue(id, out ConsoleAsset asset))
            asset.DestroyObject();

        Task<GameObject> loadTask = LoadAsset(assetBundle, assetName);

        while (!loadTask.IsCompleted)
            yield return null;

        if (loadTask.Exception != null)
        {
            Log($"Failed to load {assetBundle}.{assetName}");

            yield break;
        }

        if (loadTask.Result == null)
        {
            // No asset of that name in the bundle: say so instead of
            // Instantiate(null) throwing every time someone presses the
            // button, which reads as "the button does nothing".
            Log($"Asset {assetName} not found in {assetBundle}");

            yield break;
        }

        GameObject targetObject = Instantiate(loadTask.Result);
        new GameObject(uniqueKey).transform.SetParent(targetObject.transform, false);

        if (addSurfaceOverride)
            foreach (Transform child in targetObject.GetComponentsInChildren<Transform>(true))
            {
                if (child.GetComponent<MeshCollider>() == null)
                    continue;

                if (child.GetComponent<GorillaSurfaceOverride>() == null)
                    child.gameObject.AddComponent<GorillaSurfaceOverride>();
            }

        ConsoleAssets.Add(id, new ConsoleAsset(id, targetObject, assetName, assetBundle));

        // King Minos is the one asset that gets to move: he rears up on
        // spawn and then sways, breathes and works his arms for the length
        // of his song instead of standing frozen. Runs locally on every
        // client that receives the spawn, so no bone data crosses the wire.
        if (assetBundle == "riftix_minos")
            StartCoroutine(MinosAnimate(targetObject));

        // Mahoraga stands behind you and lives: the wheel turns, hands on
        // the body ring the strike and broadcast the hit to the room.
        if (assetBundle == "mahoraga")
            StartCoroutine(MahoragaAnimate(id, targetObject));

        // The tornado spins its whole body and slow-roams the map; only
        // the client that spawned it walks it (see TornadoAnimate).
        if (assetBundle == "tornado")
            StartCoroutine(TornadoAnimate(id, targetObject));

        // The 2026 Peak pops in, orbits its cards and breathes for as
        // long as it is up; its fade-out starts when the button goes off
        // (see PeakAnimate).
        if (assetBundle == "peak2026")
            StartCoroutine(PeakAnimate(id, targetObject));
    }

    private IEnumerator ModifyConsoleAsset(int id, Action<ConsoleAsset> action, bool isAudio = false)
    {
        if (!PhotonNetwork.InRoom)
        {
            Log("Attempt to retrieve asset while not in room");

            yield break;
        }

        if (!ConsoleAssets.ContainsKey(id))
        {
            float timeoutTime = Time.time + 10f;

            while (Time.time < timeoutTime && !ConsoleAssets.ContainsKey(id))
                yield return null;
        }

        if (!ConsoleAssets.TryGetValue(id, out ConsoleAsset asset))
        {
            Log("Failed to retrieve asset from ID");

            yield break;
        }

        if (!PhotonNetwork.InRoom)
        {
            Log("Attempt to retrieve asset while not in room");

            yield break;
        }

        if (isAudio && asset.PauseAudioUpdates)
        {
            float timeoutTime = Time.time + 10f;

            while (Time.time < timeoutTime && asset.PauseAudioUpdates)
                yield return null;
        }

        if (isAudio && asset.PauseAudioUpdates)
        {
            Log("Failed to update audio data");

            yield break;
        }

        action.Invoke(asset);
    }

    private void DestroyColliders(GameObject gameobject)
    {
        foreach (Collider collider in gameobject.GetComponentsInChildren<Collider>(true))
            collider.Destroy();
    }

    private IEnumerator PreloadAssetBundle(string bundleName)
    {
        if (AssetBundlePool.ContainsKey(bundleName))
            yield break;

        Task loadTask = LoadAssetBundle(bundleName);

        while (!loadTask.IsCompleted)
            yield return null;
    }

    private void ClearConsoleAssets()
    {
        adminRigTarget = null;

        // Snapshot the collection first: DestroyObject removes its own entry,
        // and removing while enumerating the dictionary throws - which aborted
        // the loop and left the rest of the room's assets alive in the scene.
        foreach (ConsoleAsset asset in ConsoleAssets.Values.ToList())
            asset.DestroyObject();

        ConsoleAssets.Clear();

        // The picture, hammer, Travis, Steam Icon and Jurassic logo switches
        // claimed to spawn these; with the room's assets gone they must read
        // OFF again instead of pointing at nothing.
        Menu.ConsoleAssetPages.ResetSwitches();
    }

    private void SanitizeConsoleAssets()
    {
        // Materialise before destroying: DestroyObject removes the entry the
        // lazy Where is still walking, which throws mid-enumeration - and this
        // runs every frame from Update, so the exception repeated each frame.
        foreach (ConsoleAsset asset in ConsoleAssets.Values.Where(asset => asset.AssetObject == null ||
                                                                           !asset.AssetObject.activeSelf)
                                                  .ToList())
            asset.DestroyObject();
    }

    private void SyncConsoleAssets(NetPlayer joiningPlayer)
    {
        BlockedCheck();

        if (joiningPlayer == NetworkSystem.Instance.LocalPlayer)
            return;

        if (ConsoleAssets.Count <= 0)
            return;

        Player masterAdministrator = GetMasterAdministrator();

        if (masterAdministrator == null || !PhotonNetwork.LocalPlayer.Equals(masterAdministrator))
            return;

        foreach (ConsoleAsset asset in ConsoleAssets.Values)
        {
            // An asset whose object died right before this join has no
            // transform to read; skip it instead of throwing inside the loop
            // and silently dropping every remaining asset for the joiner.
            if (asset.AssetObject == null)
                continue;

            ExecuteCommand("asset-spawn", joiningPlayer.ActorNumber, asset.AssetBundle, asset.AssetName,
                    asset.AssetId);

            if (asset.ModifiedPosition)
                ExecuteCommand("asset-setposition", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.position);

            if (asset.ModifiedRotation)
                ExecuteCommand("asset-setrotation", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.rotation);

            // A column that has been roaming is not where its spawn put
            // it: hand the joiner the transform as it stands now, or the
            // tornado sits still at its planting spot until the owner's
            // next "tornado-sync" lands.
            if (asset.AssetBundle == "tornado")
                ExecuteCommand("tornado-sync", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.position, asset.AssetObject.transform.rotation);

            if (asset.ModifiedLocalPosition)
                ExecuteCommand("asset-setlocalposition", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.localPosition);

            if (asset.ModifiedLocalRotation)
                ExecuteCommand("asset-setlocalrotation", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.localRotation);

            if (asset.ModifiedScale)
                ExecuteCommand("asset-setscale", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.AssetObject.transform.localScale);

            // The transform sync above says nothing about what is ON the asset:
            // without this, a player joining after a picture or video went out
            // would receive a bare screen with no texture and no sound.
            if (asset.ModifiedTexture)
                ExecuteCommand("asset-settexture", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.TextureObject, asset.TextureUrl);

            if (asset.ModifiedVideo)
                ExecuteCommand("asset-setvideo", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.VideoObject, asset.VideoUrl, asset.VideoAudioOnly);

            // A picture panel that had its VideoPlayer taken out of the
            // picture needs the same taken out for the joiner, or their
            // fresh player gets a vote on what the plane shows.
            if (asset.VideoNoRender && asset.VideoObject != null)
                ExecuteCommand("asset-videonorender", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.VideoObject);

            // The Jurassic logo's song is baked into the asset; the joiner
            // needs the play command or their copy sits silent.
            if (asset.ModifiedSound)
                ExecuteCommand("asset-playsound", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.SoundObject);

            if (asset.BindedToIndex >= 0)
                ExecuteCommand("asset-setanchor", joiningPlayer.ActorNumber, asset.AssetId,
                        asset.BindedToIndex,      asset.BindPlayerActor);

            // The anchor puts the Steam Icon on the spawner's rig; the state
            // snapshot is what makes it animate. A joiner gets both, or they
            // would inherit a frozen logo.
            Menu.ConsoleAssetPages.ForwardSteamIconState(asset.AssetId, joiningPlayer.ActorNumber);
        }

        // The night and the rain went out as a raise event, which a joiner
        // never receives - hand the room's atmosphere over with the rest,
        // or they walk into a storm nobody told them about.
        Menu.ConsoleAssetPages.ForwardAtmosphere(joiningPlayer.ActorNumber);

        PhotonNetwork.SendAllOutgoingCommands();
    }

    public static int GetFreeAssetID()
    {
        int id;
        do
        {
            id = Random.Range(0, int.MaxValue);
        } while (ConsoleAssets.ContainsKey(id));

        return id;
    }

    public class ConsoleAsset(int assetId, GameObject assetObject, string assetName, string assetBundle)
    {
        public readonly string AssetBundle = assetBundle;

        public readonly string     AssetName   = assetName;
        public readonly GameObject AssetObject = assetObject;
        public          GameObject BindedObject;

        public int BindedToIndex = -1;
        public int BindPlayerActor;

        public bool ModifiedLocalPosition;
        public bool ModifiedLocalRotation;

        public bool ModifiedPosition;
        public bool ModifiedRotation;

        public bool ModifiedScale;

        public bool ModifiedTexture;

        public bool ModifiedVideo;

        public bool ModifiedSound;

        public bool PauseAudioUpdates;

        public string TextureObject;

        public string TextureUrl;

        public string VideoObject;

        public string VideoUrl;

        // True when the video was asked for audio only (APIOnly): the joiner
        // must be handed the same mode, or their fresh VideoPlayer would
        // repaint the plane the picture sits on.
        public bool VideoAudioOnly;

        // True when a picture asset had its VideoPlayer taken out of the
        // picture entirely - re-sent with the rest to every joiner.
        public bool VideoNoRender;

        public string SoundObject;

        public int AssetId { get; } = assetId;

        public void BindObject(int bindPlayer, int bindPosition)
        {
            BindedToIndex   = bindPosition;
            BindPlayerActor = bindPlayer;

            VRRig      rig = GetVRRigFromPlayer(PhotonNetwork.NetworkingClient.CurrentRoom.GetPlayer(BindPlayerActor));

            GameObject targetAnchorObject = BindedToIndex switch
                                            {
                                                    0     => rig.headMesh,
                                                    1     => rig.leftHandTransform.parent.gameObject,
                                                    2     => rig.rightHandTransform.parent.gameObject,
                                                    3     => rig.bodyTransform.gameObject,
                                                    var _ => null,
                                            };

            if (targetAnchorObject != null)
                AssetObject.transform.SetParent(targetAnchorObject.transform, false);
        }

        public void SetPosition(Vector3 position)
        {
            ModifiedPosition               = true;
            AssetObject.transform.position = position;
        }

        public void SetRotation(Quaternion rotation)
        {
            ModifiedRotation               = true;
            AssetObject.transform.rotation = rotation;
        }

        public void SetLocalPosition(Vector3 position)
        {
            ModifiedLocalPosition               = true;
            AssetObject.transform.localPosition = position;
        }

        public void SetLocalRotation(Quaternion rotation)
        {
            ModifiedLocalRotation               = true;
            AssetObject.transform.localRotation = rotation;
        }

        public void SetScale(Vector3 scale)
        {
            ModifiedScale                    = true;
            AssetObject.transform.localScale = scale;
        }

        public void PlayAudioSource(string objectName, string audioClipName = null)
        {
            AudioSource audioSource = AssetObject.transform.Find(objectName).GetComponent<AudioSource>();

            // An explicit clip name is a backstop for sources whose baked-in
            // clip did not come through; never overwrite a working clip with
            // a failed lookup (that would silence a source that plays fine).
            if (audioClipName != null &&
                AssetBundlePool[AssetBundle].LoadAsset<AudioClip>(audioClipName) is AudioClip loaded)
                audioSource.clip = loaded;

            // A resend of the clip that is already playing must not restart
            // the song (same rule as SetVideoURL): the Jurassic logo re-sends
            // its sound with the placement for clients still downloading.
            if (audioSource.isPlaying)
                return;

            // Remembered so SyncConsoleAssets can hand the same song to
            // players who join after the sound went out.
            ModifiedSound = true;
            SoundObject   = objectName;

            audioSource.Play();
        }

        public void PlayAnimation(string objectName, string animationClip) =>
                AssetObject.transform.Find(objectName).GetComponent<Animator>().Play(animationClip);

        public void StopAudioSource(string objectName) =>
                AssetObject.transform.Find(objectName).GetComponent<AudioSource>().Stop();

        public void ChangeAudioVolume(string objectName, float volume)
        {
            if (AssetObject.transform.Find(objectName).TryGetComponent(out AudioSource source))
                source.volume = volume;

            if (AssetObject.transform.Find(objectName).TryGetComponent(out VideoPlayer video))
                video.SetDirectAudioVolume(0, volume);
        }

        // The url and object are remembered so SyncConsoleAssets can hand the
        // same picture/video to players who join after the commands went out.
        public void SetVideoURL(string objectName, string urlName, bool audioOnly = false)
        {
            ModifiedVideo = true;
            VideoObject   = objectName;
            VideoUrl      = urlName;

            // asset-videonorender may have switched the player off for a
            // picture screen; a video command that arrives afterwards has
            // to be able to bring it back.
            //
            // A path that matches nothing must log and stop: calling
            // TryGetComponent on the null Transform is the
            // NullReferenceException that silently killed the peak's url.
            Transform videoT = AssetObject.transform.Find(objectName);

            if (videoT == null || !videoT.TryGetComponent(out VideoPlayer video))
            {
                Log($"SetVideoURL: no VideoPlayer at '{objectName}' under {AssetObject.name}");

                return;
            }

            video.enabled = true;

            // Audio-only screens (the song under a picture that must stay
            // visible): this prefab's VideoPlayer renders in MaterialOverride
            // mode, which repaints the plane's _MainTex with every frame -
            // APIOnly keeps the Direct-mode audio and lets the texture show.
            if (audioOnly)
            {
                VideoAudioOnly    = true;
                video.renderMode  = VideoRenderMode.APIOnly;
            }

            // A resend of the clip that is already playing must not restart the
            // song, so only touch the player when the clip is new or playback
            // stopped - the url setter alone does not always start playback.
            if (video.url == urlName && video.isPlaying)
                return;

            // A VideoPlayer fails silently - a file it cannot decode or a
            // url that dies gives no log line of its own, so hook its error
            // (idempotent for the same static handlers).
            video.errorReceived -= OnVideoError;
            video.errorReceived += OnVideoError;
            video.started -= OnVideoStarted;
            video.started += OnVideoStarted;

            video.url = urlName;
            video.Play();

            Log($"SetVideoURL: playing {urlName} (audioOnly={audioOnly})");
        }

        // Where every silent VideoPlayer failure ends up instead of nowhere.
        private static void OnVideoError(VideoPlayer source, string message) =>
                Log($"VideoPlayer error: {message} ({source.url})");

        // The file downloaded and decoding began - audio can actually be
        // heard from here (SetVideoURL's own line only proves Play() was
        // asked for).
        private static void OnVideoStarted(VideoPlayer source) =>
                Log($"VideoPlayer started: {source.url}");

        // A picture asset with no video of its own: take the VideoPlayer out
        // of the picture for good, so nothing but asset-settexture can paint
        // the plane.
        public void StopVideoRendering(string objectName)
        {
            VideoNoRender = true;
            VideoObject   = objectName;

            if (!AssetObject.transform.Find(objectName).TryGetComponent(out VideoPlayer video))
                return;

            // APIOnly alone still leaves playOnAwake armed: take the
            // component out of the picture for good so nothing repaints
            // the plane's texture slots behind asset-settexture's back.
            video.renderMode  = VideoRenderMode.APIOnly;
            video.playOnAwake = false;
            video.Stop();
            video.enabled     = false;
        }

        public void SetTextureURL(string objectName, string urlName)
        {
            ModifiedTexture = true;
            TextureObject   = objectName;
            TextureUrl      = urlName;

            instance.StartCoroutine(instance.GetTextureResource(urlName, texture =>
            {
                // VideoMat's compiled shader binds only _BaseMap - it
                // declares _MainTex but never samples it, so a lone
                // SetTexture("_MainTex") was accepted and displayed as
                // nothing (blank white panels). Stamp every texture
                // slot the material carries, guarded, same rule as the
                // icon chain's ApplyPlateTexture.
                if (texture == null || AssetObject == null)
                    return;

                Transform target = AssetObject.transform.Find(objectName);

                if (target != null && target.TryGetComponent(out Renderer renderer))
                    ApplyPlateTexture(renderer.material, texture);
                else
                    Log($"SetTextureURL: no renderer named '{objectName}'");
            }));
        }

        public void SetColor(string objectName, Color color) =>
                AssetObject.transform.Find(objectName).GetComponent<Renderer>().material.color = color;

        public void SetAudioURL(string objectName, string urlName)
        {
            PauseAudioUpdates = true;
            instance.StartCoroutine(instance.GetSoundResource(urlName, audio =>
                                                                       {
                                                                           AssetObject.transform.Find(objectName)
                                                                                          .GetComponent<AudioSource>()
                                                                                          .clip =
                                                                                   audio;

                                                                           PauseAudioUpdates = false;
                                                                       }));
        }

        public void DestroyObject()
        {
            Destroy(AssetObject);
            ConsoleAssets.Remove(AssetId);
        }
    }
}