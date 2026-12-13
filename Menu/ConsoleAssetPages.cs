using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using GorillaLocomotion;
using GorillaTag.Gravity;
using Photon.Pun;
using Photon.Realtime;
using StupidTemplate.Classes;
using StupidTemplate.Notifications;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.XR;
using GTConsole = StupidTemplate.Classes.Console.Console;
using HamburburData = StupidTemplate.Classes.Console.HamburburData;
using ConsoleUtils = StupidTemplate.Classes.Console.ConsoleUtils;

namespace StupidTemplate.Menu;

// The small Console Assets page: a picture, the Thor hammer, the Travis
// statue, the Steam Icon and the Jurassic logo.
//
// Press the picture and the TikTok picture - a still photo with its song baked
// into a single mp4 - appears on a bare screen floating in front of you: no TV
// furniture, just the picture turned to face you. Every command goes out with
// ReceiverGroup.All, so the whole room spawns the same screen at the same spot
// showing the same picture; players who join later get it through Console's
// asset sync (which re-sends the texture and the video url).
//
// Press the hammer and Mjolnir - Lowpoly_hamm wrapped in a root named
// ThorHammer, longest edge fitted to 0.55 m, colliders stripped at build time -
// lands on your left hand, also networked. Hold it above your head and the
// whole room gets a lightning strike on it; late joiners get the hammer through
// the same asset sync (anchor and grip pose re-sent).
//
// Press Travis and the travisscott statue from Console's ServerData appears
// three metres in front of you, standing on the floor and turned to face you -
// networked, with the placement re-sent twelve seconds later for anyone still
// downloading the 5.46 MB bundle.
//
// The Steam Icon is the glowing Steam logo: it spawns from this repo's
// bundles/steamicon, sits on an anchor you pick (hand or head) and animates
// on the owner's client - bobbing, spinning, glowing and shedding sparks.
// Only the client that pressed the button runs the animation; everyone else
// just sees the anchored object through the usual asset sync.
public abstract class ConsoleAssetPages
{
    // The bare-screen asset from the Console bundle: root "VideoPlayer" with a
    // single Plane child "Video" (built-in 10x10 plane on a custom VideoMat
    // shader - its _MainTex is exactly what asset-settexture writes, so the
    // photo lands on the mesh even though the VideoPlayer itself renders to a
    // RenderTexture nobody displays).
    private const string ScreenBundle = "console.main1";
    private const string ScreenAsset  = "VideoPlayer";
    private const string ScreenChild  = "Video";

    // "The Park is Closed" (Jurassic World OST) under the TikTok picture,
    // encoded as park.mp4 and committed to this menu's public repo. Served
    // straight off raw.githubusercontent.com: no redirect hop for the player
    // to follow, and Range requests are answered, which is what Unity's
    // VideoPlayer needs to stream a file. The VideoPlayer's audio runs in
    // Direct mode, so the song plays without an AudioSource.
    private const string PictureVideoUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/park.mp4";

    // The photo itself on the plane's _MainTex: the video frames go to an
    // internal RenderTexture that is never displayed, so this is what the room
    // actually sees. Portrait shot, so the plane is scaled to match its
    // 2160x2752 aspect instead of the stock 16:9.
    private const string PictureImageUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/park.jpg";

    // How far in front of your face the picture floats.
    private const float SpawnDistance = 3f;

    // The plane measures 15.24 x 8.52 units at scale 1 (10 unit mesh through
    // the child's 1.524/0.852 scale), so these give roughly 0.95 x 1.20 m -
    // the photo's own aspect ratio, about 22 degrees tall at 3 metres.
    private static readonly Vector3 PictureScale = new(0.062f, 0.141f, 0.062f);

    private static int pictureAssetId = -1;

    // The Thor hammer: Lowpoly_hamm wrapped in a root named ThorHammer, its
    // longest edge fitted to 0.55 m and its colliders stripped at build time
    // (Assets/Build Thor Hammer Bundle in the bundle project), committed to
    // this repo under bundles/ - ServerData has no room for it, so Console
    // falls back to RiftixAssetsURL when the download there misses.
    private const string HammerBundle = "thor_hammer";
    private const string HammerAsset  = "ThorHammer";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int HammerAnchor = 1;

    // How far above your head the hammer must be to call a bolt; the hand has
    // to drop back below your head between strikes (hysteresis - holding it up
    // there cannot machine-gun bolts).
    private const float RaiseHeight = 0.2f;

    private static int hammerAssetId = -1;

    // The cowboy set: Cowboy Hat (head anchor) and Schofield (right hand),
    // wrapped roots built by Assets/Build Cowboy Set Bundle in the bundle
    // project and committed to this repo under bundles/cowboy_set - like
    // the hammer, ServerData has no room for it, so Console falls back to
    // RiftixAssetsURL when the download there misses.
    private const string CowboyBundle   = "cowboy_set";
    private const string CowboyHatAsset = "CowboyHatRiftix";
    private const string CowboyGunAsset = "SchofieldRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int CowboyHatAnchor = 0;
    private const int CowboyGunAnchor = 2;

    // Half the wrapper's barrel length: the wrapper is built with the
    // Schofield's longest axis down +Z and its centre as the pivot, so the
    // muzzle is exactly this far along the local forward.
    private const float CowboyMuzzleForward = 0.15f;

    private const float CowboySpinSpeed    = 420f; // degrees per second
    private const float CowboyBulletSpeed  = 55f;  // metres per second

    private static int cowboyHatAssetId = -1;
    private static int cowboyGunAssetId  = -1;

    // Bumped by every piece-spawn run, by RemoveCowboy and by the room
    // reset: a run that wakes up to a newer generation stands down
    // instead of spawning ids nobody owns (see SpawnCowboyPieces).
    private static int cowboySpawnEpoch;

    // The Schofield's local show: the flourish (angle kept across the
    // post-shot pause so it resumes cleanly from level), the trigger edge,
    // the bullet in flight, the muzzle flash burning down, and the kills
    // this client is currently staging.
    private static float      cowboySpinAngle;
    private static float      cowboySpinResumeAt = float.NegativeInfinity;
    private static bool       cowboyTriggerWasDown;
    private static GameObject cowboyBullet;
    private static Vector3    cowboyBulletVelocity;
    private static float      cowboyBulletLife;
    private static GameObject cowboyFlash;
    private static float      cowboyFlashUntil = float.NegativeInfinity;
    private static int        cowboyKillEpoch;
    private static readonly List<VRRig> cowboyKills = new();

    public static string PictureDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("TikTok Picture");

        return
                $"TikTok Picture: {(button != null && button.enabled
                                             ? "<color=green>ON</color>"
                                             : "<color=red>OFF</color>")}";
    }

    public static string HammerDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Thor Hammer");

        return
                $"Thor Hammer: {(button != null && button.enabled
                                              ? "<color=green>ON</color>"
                                              : "<color=red>OFF</color>")}";
    }

    public static void SpawnPicture()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states are replayed at startup before the menu has
            // ever been opened: that path flips back off quietly (the state
            // saves as OFF, so it cannot come back every launch). Any real
            // press - VR menu or desktop GUI - gets the refusal reason.
            SetSwitchOff("TikTok Picture");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("TikTok Picture");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        // Float it SpawnDistance metres ahead of you at eye height, turned to
        // face you. The plane's normal points along the root's +Z after the
        // child's built-in 90 degree tilt, and its UVs run so that +Z at the
        // viewer keeps the photo upright and unmirrored - so plain
        // LookRotation back at your head is the whole orientation.
        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        Vector3 position = head.position + forward * SpawnDistance;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        pictureAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds), so the screen arrives in
        // place with the picture already on it.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ScreenBundle, ScreenAsset, pictureAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, pictureAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, pictureAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, pictureAssetId, PictureScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, pictureAssetId, ScreenChild,
                PictureImageUrl);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, pictureAssetId, ScreenChild,
                PictureVideoUrl);

        NotifiLib.SendNotification("Picture is up.");

        CoroutineManager.Instance.StartCoroutine(ResendPicture());
    }

    public static void RemovePicture()
    {
        DestroyAsset(pictureAssetId);

        pictureAssetId = -1;
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-up commands (Console waits ten seconds for the asset), so
    // re-send everything once everyone has had twelve seconds to catch up.
    // SetVideoURL skips a clip that is already playing, so the song does not
    // restart on this pass.
    private static IEnumerator ResendPicture()
    {
        yield return new WaitForSeconds(12f);

        if (!Alive(pictureAssetId))
            yield break;

        Transform screen = GTConsole.ConsoleAssets[pictureAssetId].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, pictureAssetId, screen.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, pictureAssetId, screen.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, pictureAssetId, PictureScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, pictureAssetId, ScreenChild,
                PictureImageUrl);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, pictureAssetId, ScreenChild,
                PictureVideoUrl);
    }

    // ---------------------------------------------------------------------
    // Holy Picture: the meme picture that comes out of the ground. The
    // photo is this repo's media/holy.jpg - a 364 x 364 square crop of the
    // painting - and its thirteen second song media/holy.mp4, both served
    // straight off raw.githubusercontent like the TikTok picture: no
    // redirect hop and Range answered, which is what Unity's VideoPlayer
    // streams best. The press takes you to the forest beach's picnic
    // table - the one by the gazebo, the game's own asset name is the
    // typo "PincicTable" - stands you beside it and buries the picture
    // in the ground just beyond it; it rises out of the earth into the
    // air, ending four metres above your eyes, while a warm light
    // pulses off it and gold sparkles drift up - the light and sparkles
    // are local (like the Steam Icon's FX: there is no command to hang
    // a light on the room's copy), the picture, the rise keyframes and
    // the song are networked.
    // ---------------------------------------------------------------------

    private const string HolyImageUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/holy.jpg";

    private const string HolyVideoUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/holy.mp4";

    // The photo is a square, and huge: 6 m per side (it started as a
    // 0.54 x 1.20 m rectangle). The plane measures 15.24 x 8.52 units at
    // scale 1 - x drives the width, y the height (see PictureScale) - so
    // the two divisors are what keep the sides equal.
    private const float HolySize = 6f;

    private static readonly Vector3 HolyScale =
            new(HolySize / 15.24f, HolySize / 8.52f, HolySize / 15.24f);

    // The picture starts with its centre a half-height under the ground in
    // front of you (nothing of it shows) and finishes this far above your
    // eyes - so it bursts out of the earth and keeps floating up. The
    // ease-out keeps it quick off the mark and gentle at the top.
    private const float HolyFloatHeight = 4f;
    private const float HolyRiseTime    = 4f;

    // Where the everyday Forest copy of the picnic table sits, read out
    // of the game's own level0 scene - the fallback for the moment the
    // live object cannot be found (culled, renamed by an update).
    private static readonly Vector3 ForestTablePosition = new(-22.961f, 3.492f, -141.412f);

    private static int holyAssetId = -1;

    // Cancels a spawn still waiting on the Beach teleport (toggle off,
    // room reset, re-press) - the Big TV's tvSpawnEpoch for this button.
    private static int holySpawnEpoch;

    // Cancels a rise still in flight (toggle off, room reset, re-press).
    private static int holyRiseEpoch;

    // Which asset carries this client's local light and sparkles: the
    // spawner's own picture while the switch is on, otherwise the first
    // copy in the room whose texture url is ours - the fingerprint that
    // works for pictures spawned by other RIFTIX clients too.
    private static int holyFxAssetId = -1;

    // The FX stay off until the picture's centre has cleared the ground,
    // so the light does not shine through the terrain while it is still
    // buried. A remote adoption skips the wait (it sets no spawn).
    private static float holyFxMinY = float.NegativeInfinity;

    private static Light         holyFxLight;
    private static ParticleSystem holyFxSparkles;

    public static string HolyPictureDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Holy Picture");

        return
                $"Holy Picture: {(button != null && button.enabled
                                          ? "<color=green>ON</color>"
                                          : "<color=red>OFF</color>")}";
    }

    public static void SpawnHolyPicture()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Holy Picture");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        CoroutineManager.Instance.StartCoroutine(HolyPictureSpawn(++holySpawnEpoch));
    }

    public static void RemoveHolyPicture()
    {
        // Cancels a spawn still waiting on the teleport, then a rise still
        // in flight.
        holySpawnEpoch++;
        holyRiseEpoch++;

        DestroyAsset(holyAssetId);

        holyAssetId = -1;

        // From here a remote copy (if any) may get the FX straight away.
        holyFxMinY = float.NegativeInfinity;
    }

    // The show belongs at the forest beach picnic table, so the press
    // finds that table (the live object first, the level0 coordinates as
    // the fallback), stands you a few metres out from it on the side you
    // are watching from and buries the picture in the ground just beyond
    // the table, turned to face you. The spawn itself goes in BURIED: the
    // floor under that spot picks the ground, and the picture starts with
    // its centre half a panel below it so nothing of it shows until the
    // rise drags it out of the earth.
    private static IEnumerator HolyPictureSpawn(int epoch)
    {
        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("Holy Picture");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            yield break;
        }

        Transform table   = FindForestPicnicTable();
        Vector3  tablePos = table != null ? table.position : ForestTablePosition;

        // The side of the table the player is pressing from is the side
        // they watch from. Someone standing on the table itself gets the
        // table's own forward instead.
        Vector3 viewDirection = head.position - tablePos;
        viewDirection.y = 0f;

        if (viewDirection.sqrMagnitude < 0.01f)
        {
            viewDirection = table != null ? table.forward : Vector3.forward;
            viewDirection.y = 0f;
        }

        if (viewDirection.sqrMagnitude < 0.01f)
            viewDirection = Vector3.forward;

        viewDirection.Normalize();

        // Stand them a few metres out on that side, on real floor close
        // to the table's own level; the far side is tried before giving
        // up and letting the press happen wherever they already are.
        bool stood = TryFindStandSpot(tablePos, viewDirection, out Vector3 standSpot) ||
                     TryFindStandSpot(tablePos, -viewDirection, out standSpot);

        if (stood)
        {
            ConsoleUtils.TeleportPlayer(standSpot);

            // Let the teleport land before measuring again.
            yield return null;

            localRig = VRRig.LocalRig;
            head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                               ? localRig.head.rigTarget.transform
                               : null;

            // Staleness BEFORE the failure branch: a superseded spawn
            // must not flip the freshly re-enabled button back off just
            // because its own head lookup failed.
            if (epoch != holySpawnEpoch)
                yield break;

            if (head == null)
            {
                SetSwitchOff("Holy Picture");

                if (!Preferences.RestoringButtonStates)
                    NotifiLib.SendNotification("Could not find your head - try again inside a room.");

                yield break;
            }
        }

        // The picture goes into the ground just beyond the table from
        // where the player ended up, so the table sits in front of the
        // panel and nothing of the two intersect during the rise.
        Vector3 sideDirection = head.position - tablePos;
        sideDirection.y = 0f;

        if (sideDirection.sqrMagnitude < 0.01f)
            sideDirection = viewDirection;

        sideDirection.Normalize();

        Vector3 position = tablePos - sideDirection * 1.2f;
        position.y = tablePos.y;

        // Ground under the picture: cast from just above the verified
        // standing floor (or the table's own level) - low enough to stay
        // under the gazebo roof, high enough to reach the earth.
        Vector3 groundRay = position;
        groundRay.y = (stood ? standSpot.y : tablePos.y) + 0.5f;

        float groundY = Physics.Raycast(groundRay, Vector3.down, out RaycastHit ground, 12f)
                                ? ground.point.y
                                : head.position.y - 1f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -sideDirection;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        Vector3 start = position;
        start.y = groundY - (HolySize * 0.5f) - 0.1f;

        Vector3 end = position;
        end.y = head.position.y + HolyFloatHeight;

        // The FX hold off until the picture's centre clears this height.
        holyFxMinY = groundY;

        holyAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). The room gets the
        // buried position, then the rise keyframes walk it into the air.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ScreenBundle, ScreenAsset, holyAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, holyAssetId, start);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, holyAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, holyAssetId, HolyScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, holyAssetId, ScreenChild,
                HolyImageUrl);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, holyAssetId, ScreenChild,
                HolyVideoUrl);

        NotifiLib.SendNotification(
                "The holy picture is coming out of the ground at the forest beach table - the whole room sees it.");

        CoroutineManager.Instance.StartCoroutine(
                RiseHolyPicture(++holyRiseEpoch, holyAssetId, start, end));
        CoroutineManager.Instance.StartCoroutine(ResendHolyPicture());
    }

    // The forest beach's picnic table. The game ships a copy in several
    // scenes - the FTUE tutorial, ranked, the rewind snapshot - but only
    // the everyday one lives under LocalObjects_Prefab/Forest, so match
    // the full path and skip anything under a Rewind root; a single
    // unrecognised copy anywhere is good enough too.
    private static Transform FindForestPicnicTable()
    {
        const string suffix =
                "Environment Objects/LocalObjects_Prefab/Forest/Terrain/campgroundstructure/PincicTable";

        Transform only = null;
        int       others = 0;

        foreach (Transform candidate in Resources.FindObjectsOfTypeAll<Transform>())
        {
            if (candidate == null || !candidate.gameObject.activeInHierarchy ||
                !candidate.gameObject.scene.IsValid())
                continue;

            if (candidate.name != "PincicTable")
                continue;

            string path = GetTransformPath(candidate);

            if (path.EndsWith(suffix) && !path.Contains("Rewind"))
                return candidate;

            only = candidate;
            others++;
        }

        return others == 1 ? only : null;
    }

    private static string GetTransformPath(Transform transform)
    {
        string path = transform.name;

        for (Transform parent = transform.parent; parent != null; parent = parent.parent)
            path = parent.name + "/" + path;

        return path;
    }

    // A floor point a few metres out from the table on the given side:
    // cast down from above any roof, and accept only ground close to the
    // table's own level so a cliff edge or the gazebo roof never becomes
    // the standing spot.
    private static bool TryFindStandSpot(Vector3 tablePosition, Vector3 direction, out Vector3 standSpot)
    {
        foreach (float distance in new[] { 3.5f, 4.5f, 2.5f })
        {
            Vector3 candidate = tablePosition + direction * distance;

            if (!Physics.Raycast(candidate + Vector3.up * 4f, Vector3.down, out RaycastHit hit, 16f))
                continue;

            if (hit.point.y < tablePosition.y - 1.5f || hit.point.y > tablePosition.y + 1.5f)
                continue;

            standSpot = hit.point;
            return true;
        }

        standSpot = Vector3.zero;
        return false;
    }

    // Drags the picture out of the ground and up into the air over four
    // seconds, from its buried start to the resting place above your eyes.
    // The transform moves locally every frame; the room gets a position
    // keyframe every half second (Others - this client already has the
    // exact position) and one last one at the top. SyncConsoleAssets reads
    // the live transform, so a player who joins mid-rise inherits wherever
    // it is and keeps riding the remaining keyframes. While the bundle is
    // still downloading the clock waits: the rise starts the moment the
    // picture appears, not a fixed delay after the press.
    private static IEnumerator RiseHolyPicture(int epoch, int id, Vector3 start, Vector3 end)
    {
        float elapsed  = 0f;
        float nextSync = 0.5f;

        while (elapsed < HolyRiseTime)
        {
            yield return null;

            if (epoch != holyRiseEpoch || id != holyAssetId)
                yield break;

            if (!Alive(id))
                continue;

            elapsed += Time.deltaTime;

            float k = Mathf.Clamp01(elapsed / HolyRiseTime);
            k = 1f - (1f - k) * (1f - k);

            Vector3 position = Vector3.Lerp(start, end, k);

            GTConsole.ConsoleAssets[id].AssetObject.transform.position = position;

            if (elapsed >= nextSync)
            {
                nextSync += 0.5f;

                GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, position);
            }
        }

        if (epoch != holyRiseEpoch || id != holyAssetId || !Alive(id))
            yield break;

        GTConsole.ConsoleAssets[id].AssetObject.transform.position = end;
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, end);
    }

    // Anyone still downloading the bundle when the spawn went out would
    // drop the follow-ups (Console waits ten seconds per asset), so
    // re-send everything once everyone has had twelve seconds to catch up.
    // SetVideoURL skips a clip that is already playing, so the song does
    // not restart on this pass; by twelve seconds the rise is long done,
    // so the position here is the picture's resting place.
    private static IEnumerator ResendHolyPicture()
    {
        int id = holyAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || holyAssetId != id || !Alive(id))
            yield break;

        Transform picture = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, picture.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, picture.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, HolyScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, id, ScreenChild,
                HolyImageUrl);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, id, ScreenChild,
                HolyVideoUrl);
    }

    // One line from Console's Update: adopts whichever copy of the picture
    // this client should light (its own while the switch is on, otherwise
    // the first room copy wearing our texture), hangs the FX on it and
    // keeps the warm light breathing.
    public static void HolyPictureTick()
    {
        if (GTConsole.ConsoleAssets.Count == 0)
        {
            if (holyFxAssetId >= 0)
            {
                DropHolyFX();
                holyFxAssetId = -1;
            }

            return;
        }

        int wanted = holyAssetId >= 0 ? holyAssetId : HolyRemoteCandidate();

        if (wanted != holyFxAssetId)
        {
            DropHolyFX();
            holyFxAssetId = wanted;
        }

        if (holyFxAssetId < 0 || !Alive(holyFxAssetId))
            return;

        if (holyFxLight == null)
        {
            // Not while the picture is still under ground: a point light
            // ignores terrain, so it would glow through the ground before
            // anything of the picture shows.
            Vector3 picturePosition =
                    GTConsole.ConsoleAssets[holyFxAssetId].AssetObject.transform.position;

            if (picturePosition.y >= holyFxMinY)
                CreateHolyFX(GTConsole.ConsoleAssets[holyFxAssetId].AssetObject);
        }

        if (holyFxLight != null)
            holyFxLight.intensity = 1.35f + Mathf.Sin(Time.time * 2.4f) * 0.45f;
    }

    private static int HolyRemoteCandidate()
    {
        foreach (KeyValuePair<int, GTConsole.ConsoleAsset> entry in GTConsole.ConsoleAssets)
            if (entry.Value.AssetObject != null && entry.Value.TextureUrl == HolyImageUrl)
                return entry.Key;

        return -1;
    }

    private static void DropHolyFX()
    {
        // Unity's null check reads a destroyed component as null, so an FX
        // whose picture already left the room is skipped instead of
        // throwing on .gameObject.
        if (holyFxLight != null)
            UnityEngine.Object.Destroy(holyFxLight.gameObject);

        if (holyFxSparkles != null)
            UnityEngine.Object.Destroy(holyFxSparkles.gameObject);

        holyFxLight    = null;
        holyFxSparkles = null;
    }

    // The heavenly glow: a warm point light breathing at the photo's
    // centre (it reaches both faces - lights only occlude when they cast
    // shadows) and gold sparkles drifting up its surface. The picture's
    // own scale is lopsided (see HolyScale), so the FX hang off a child
    // that counter-scales back to world size 1 - particle sizes and the
    // spark box then mean what they say.
    private static void CreateHolyFX(GameObject picture)
    {
        GameObject fxRoot = new("RIFTIX_HolyFX");
        fxRoot.transform.SetParent(picture.transform, false);
        fxRoot.transform.localScale = new Vector3(1f / HolyScale.x, 1f / HolyScale.y, 1f / HolyScale.z);

        GameObject lightObject = new("RIFTIX_HolyLight");
        lightObject.transform.SetParent(fxRoot.transform, false);

        Light light = lightObject.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = new Color(1f, 0.93f, 0.72f);
        light.range     = 16f;
        light.intensity = 1.35f;
        light.shadows   = LightShadows.None;

        holyFxLight = light;

        GameObject sparkleObject = new("RIFTIX_HolySparkles");
        sparkleObject.transform.SetParent(fxRoot.transform, false);

        ParticleSystem sparks = sparkleObject.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = sparks.main;
        main.loop            = true;
        main.playOnAwake     = true;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
        main.startSpeed      = new ParticleSystem.MinMaxCurve(0.12f, 0.3f);
        main.startSize       = new ParticleSystem.MinMaxCurve(0.03f, 0.12f);
        main.startColor      = new Color(1f, 0.92f, 0.65f, 0.85f);
        main.maxParticles    = 220;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.01f;
        main.scalingMode     = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = sparks.emission;
        emission.rateOverTime = 40f;

        // A thin box the size of the panel, so the sparkles crawl up it.
        ParticleSystem.ShapeModule shape = sparks.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale     = new Vector3(HolySize, HolySize, 0.12f);

        ParticleSystem.VelocityOverLifetimeModule velocity = sparks.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space   = ParticleSystemSimulationSpace.World;
        velocity.x       = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);
        velocity.y       = new ParticleSystem.MinMaxCurve(0.18f, 0.4f);
        velocity.z       = new ParticleSystem.MinMaxCurve(-0.03f, 0.03f);

        ParticleSystem.ColorOverLifetimeModule colorOverLife = sparks.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(new Color(1f, 0.9f, 0.6f), 1f),
                },
                new[]
                {
                        new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0.45f, 0.5f),
                        new GradientAlphaKey(0f, 1f),
                });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer sparkRenderer = sparkleObject.GetComponent<ParticleSystemRenderer>();

        Shader sparkShader =
                Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");

        if (sparkShader != null)
        {
            Material sparkMaterial = new(sparkShader);
            sparkMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(sparkRenderer, sparkMaterial);
        }

        sparkRenderer.renderMode = ParticleSystemRenderMode.Billboard;

        holyFxSparkles = sparks;
    }

    // The player who last put the night up: ourselves when the switch went
    // on, the sender of a nighton command on every other client - so the
    // day can go back when they leave the room instead of the map sitting
    // in the dark with them gone. -1 means nobody has.
    private static int dinoAtmosphereOwner = -1;

    // The night slot in the game's own time list. BetterDayNightManager
    // keeps the lightmap names in a public field, so the index is read
    // out of the live component instead of being guessed - with the
    // dumped sunrise / 10am / noon / 3pm / sunset / night order as the
    // fallback for the day that field comes back empty.
    public static int NightTimeIndex()
    {
        string[] names = BetterDayNightManager.instance != null
                                 ? BetterDayNightManager.instance.dayNightLightmapNames
                                 : null;

        if (names != null)
        {
            for (int i = 0; i < names.Length; i++)
                if (!string.IsNullOrEmpty(names[i]) &&
                    names[i].Trim().ToLowerInvariant() == "night")
                    return i;
        }

        return 5;
    }

    // Called from Console's nighton case on every client that runs it -
    // this is what remembers whose night it is.
    public static void NoteAtmosphere(int actorNumber) => dinoAtmosphereOwner = actorNumber;

    public static void ClearAtmosphereNote() => dinoAtmosphereOwner = -1;

    // The night went out as a raise event, which a player joining later
    // never receives - hand the room's atmosphere over with the rest of
    // the asset sync, or a joiner walks into a storm nobody told them
    // about.
    public static void ForwardAtmosphere(int actorNumber)
    {
        // Carry the OWNER in the command: nighton alone records the
        // sender on the receiving client, and the relay here is the
        // master admin - not necessarily the player who set the night.
        // With the relay recorded as owner, the real owner leaving did
        // nothing on the joiner (dark forever) and the relay leaving
        // cleared everybody else's night.
        if (dinoAtmosphereOwner >= 0)
            GTConsole.ExecuteCommand("nighton", actorNumber, dinoAtmosphereOwner);
    }

    // The player who set the night has left the room. There is nobody
    // left to send the clear to, so the day goes back up here, locally -
    // otherwise the map sits in the dark with them gone.
    public static void AtmosphereOwnerLeft(int actorNumber)
    {
        if (dinoAtmosphereOwner != actorNumber)
            return;

        dinoAtmosphereOwner = -1;

        if (BetterDayNightManager.instance != null)
        {
            BetterDayNightManager.instance.ClearTimeOfDay(true);
            BetterDayNightManager.instance.ClearFixedWeather(true);
        }
    }

    // ---------------------------------------------------------------------
    // Countdown: the live time event - a chessboard the size of a house
    // hanging in the sky twelve metres out and seven up, ticking the day
    // name and the hours, minutes and seconds until tomorrow midnight.
    // The board is networked like everything else on this page: it
    // spawns off this repo's media/countboard.png (dark checkerboard with
    // the teal frame baked in) on the bare console screen, so the whole
    // room sees it and Console's asset sync hands it to anyone who joins
    // later. Every RIFTIX client then hangs its own local half on the
    // room's copy - three world TextMeshPros in the game's nametag font
    // counting down, a breathing teal light and cyan sparkles - adopted
    // by texture-url fingerprint exactly like the Holy Picture's glow, so
    // a joiner gets the whole show the moment they arrive. The spawner
    // owns the motion: a rise with an overshoot onto the perch, then a
    // slow float, every position keyframed to the room twice a second
    // (everyone else just rides the keyframes); at midnight the board
    // bursts up again for the new day, every client spikes its glow -
    // and the finale below fires the show the countdown was counting
    // down to. Adele's Skyfall - the sound of the edit this came from - rides the
    // networked audio carrier: a screen scaled to nothing at your head,
    // audioOnly, so the whole room hears the song.
    // ---------------------------------------------------------------------

    // The board itself off raw.githubusercontent: 1024 x 576, eight by
    // eight dark squares with the teal frame stamped into the pixels.
    private const string CountdownBoardUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/countboard.png";

    // The song off raw.githubusercontent, muxed from the official lyric
    // video's audio into a black-frame mp4 - the VideoPlayer format this
    // menu has always streamed.
    private const string CountdownVideoUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/skyfall.mp4";

    // The sky perch: twelve metres out, seven up - thirty degrees above
    // the eye line, where it reads from anywhere in the forest.
    private const float CountdownDistance = 12f;
    private const float CountdownLift     = 7f;

    // The plane measures 15.24 x 8.52 units at scale 1 and the board
    // image is 16:9, so these give roughly 11 x 6.19 m - the checkerboard
    // stretched across the sky.
    private static readonly Vector3 CountdownScale =
            new(11f / 15.24f, 6.19f / 8.52f, 11f / 15.24f);

    // The carrier scaled to nothing: all song, no panel.
    private static readonly Vector3 CountdownAudioScale = new(0.0005f, 0.00088f, 0.0005f);

    private static int countdownAssetId = -1; // the board (networked)
    private static int countdownSongId  = -1; // the song carrier (networked)

    // Whose board this client lights: its own while the switch is on,
    // otherwise the first room copy wearing our texture - the fingerprint
    // that works for boards spawned by other RIFTIX clients too.
    private static int countdownFxAssetId = -1;

    // Cancels a spawn still in flight, the rise and float after it, and
    // the song resend (toggle off, room reset, re-press).
    private static int countdownEpoch;

    // The local half, hung off the room's board through a counter-scaled
    // root (the board sits at a fraction of world scale, so everything
    // inside keeps world-sized texts, light and sparkles).
    private static GameObject   countdownAttach;
    private static TextMeshPro  countdownTitle;
    private static TextMeshPro  countdownClock;
    private static TextMeshPro  countdownDay;
    private static Light        countdownLight;
    private static string       countdownLastClockLine;
    private static string       countdownLastDay;

    // The midnight flash: each client watches the date for itself (the
    // day turns at the same instant everywhere), so the glow bursts on
    // every screen without a command.
    private static System.DateTime countdownDayKey;
    private static float           countdownFlashUntil = float.NegativeInfinity;

    // The day the finale last fired on its own - stamped when the board
    // attaches, so a board raised at 23:59 waits for the real midnight
    // instead of firing on sight, and bumped the moment the date turns.
    private static System.DateTime countdownFinaleDay;

    // Where the board's perch moved to when the finale carried the show
    // into the new map; null means the sky perch it was spawned to. The
    // rise and float read it every pass, so the owner's room keyframes
    // follow the board across maps.
    private static Vector3? countdownRestOverride;

    public static string CountdownDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Countdown");

        if (button == null || !button.enabled)
            return "Countdown: <color=red>OFF</color>";

        return $"Countdown: <color=cyan>{CountdownClockText(CountdownRemaining())}</color>";
    }

    // Time left until the next local midnight, recomputed from the real
    // clock on every read - it cannot drift while the board is up, and it
    // is the same number for everyone (their own midnight).
    private static System.TimeSpan CountdownRemaining()
    {
        System.TimeSpan left = System.DateTime.Now.Date.AddDays(1) - System.DateTime.Now;

        return left < System.TimeSpan.Zero ? System.TimeSpan.Zero : left;
    }

    private static string CountdownClockText(System.TimeSpan left) =>
            $"{left.Hours:D2}:{left.Minutes:D2}:{left.Seconds:D2}";

    // Tomorrow's weekday, in English whatever the machine's locale says.
    private static string CountdownDayName() =>
            System.DateTime.Now.Date.AddDays(1)
                    .ToString("dddd", System.Globalization.CultureInfo.InvariantCulture)
                    .ToUpperInvariant();

    public static void SpawnCountdown()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Countdown");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (CountdownRemoteCandidate() >= 0)
        {
            // The room already has one up (another admin's) - the show is
            // already on its way to everyone; join it, do not double it.
            SetSwitchOff("Countdown");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("The countdown is already up in the room.");

            return;
        }

        countdownEpoch++;

        CoroutineManager.Instance.StartCoroutine(CountdownShow(countdownEpoch));
        CoroutineManager.Instance.StartCoroutine(CountdownSong(countdownEpoch));

        UnityEngine.Debug.Log("[RIFTIX] Countdown: button accepted - board and song on the way");
    }

    public static void RemoveCountdown()
    {
        countdownEpoch++;

        int board = countdownAssetId;
        countdownAssetId = -1;

        if (Alive(board))
        {
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, board);
            UnityEngine.Debug.Log("[RIFTIX] Countdown: off - board down for the room");
        }
        else if (board >= 0)
        {
            // The board was asked for but has not finished loading - wait
            // it out and take it down the moment it lands, or a bare
            // screen hangs in the sky forever.
            CoroutineManager.Instance.StartCoroutine(KillCountdownLate(board, "board"));
        }

        int song = countdownSongId;
        countdownSongId = -1;

        if (Alive(song))
        {
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, song);
            UnityEngine.Debug.Log("[RIFTIX] Countdown: off - song stopped");
        }
        else if (song >= 0)
        {
            CoroutineManager.Instance.StartCoroutine(KillCountdownLate(song, "song"));
        }

        DropCountdownFX();
        StopFinale();
    }

    // Waits for a cancelled spawn that is still loading and kills it as
    // soon as it exists - but never one that has since become a live
    // asset (the free-id scan can hand the same id to a fresh spawn).
    private static IEnumerator KillCountdownLate(int id, string what)
    {
        for (int i = 0; i < 12 && !Alive(id); i++)
            yield return new WaitForSeconds(1f);

        if (Alive(id) && id != countdownAssetId && id != countdownSongId)
        {
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, id);
            UnityEngine.Debug.Log($"[RIFTIX] Countdown: late-killed cancelled {what} {id}");
        }
    }

    // The spawner's half: the board goes up at the sky perch, rises the
    // last four metres with an overshoot, then floats - every transform
    // keyframed to the room twice a second (ReceiverGroup.Others: this
    // client already has the exact transform), so everyone rides the
    // same motion and a joiner inherits the live transform through
    // Console's asset sync. At midnight it bursts up again for the new
    // day.
    private static IEnumerator CountdownShow(int epoch)
    {
        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("Countdown");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again.");

            yield break;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        Vector3 rest = head.position + forward * CountdownDistance + Vector3.up * CountdownLift;

        Vector3 toPlayer = head.position - rest;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        int id = GTConsole.GetFreeAssetID();
        countdownAssetId = id;

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds), so the board
        // arrives in the sky with its texture already on it.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ScreenBundle, ScreenAsset, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, rest);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, CountdownScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, id, ScreenChild,
                CountdownBoardUrl);

        UnityEngine.Debug.Log($"[RIFTIX] Countdown: board {id} sent to the sky");

        if (epoch != countdownEpoch)
        {
            // Turned off while the commands were still going out.
            DestroyAsset(id);

            if (countdownAssetId == id)
                countdownAssetId = -1;

            yield break;
        }

        // Anyone still downloading the bundle when the spawn went out
        // would drop the follow-ups, so re-send everything once everyone
        // has had twelve seconds to catch up.
        CoroutineManager.Instance.StartCoroutine(ResendCountdownBoard(epoch, id));

        // The bundle can take seconds to land; the rise starts the moment
        // the board appears, not a fixed delay after the press.
        for (int i = 0; i < 600 && !Alive(id); i++)
        {
            if (epoch != countdownEpoch)
                yield break;

            yield return null;
        }

        if (epoch != countdownEpoch || !Alive(id))
            yield break;

        Transform boardTransform = GTConsole.ConsoleAssets[id].AssetObject.transform;

        const float riseTime = 1.6f;

        System.DateTime day = System.DateTime.Now.Date;

        while (epoch == countdownEpoch && countdownAssetId == id && Alive(id))
        {
            // A finale that carried the show into the new map points the
            // perch there; otherwise the sky perch it was spawned to.
            Vector3 perch = countdownRestOverride ?? rest;

            // One rise: from four metres below the perch, easing out and
            // overshooting the resting place before it settles
            // (ease-out-back) - the transform moves locally every frame
            // and the room gets a position keyframe every half second.
            Vector3 start = perch - Vector3.up * 4f;
            float   elapsed = 0f;
            float   syncAt  = Time.time + 0.5f;

            while (elapsed < riseTime)
            {
                yield return null;

                if (epoch != countdownEpoch || countdownAssetId != id || !Alive(id))
                    yield break;

                elapsed += Time.deltaTime;

                float k = Mathf.Clamp01(elapsed / riseTime);
                float e = k - 1f;
                float back = 1f + 2.70158f * e * e * e + 1.70158f * e * e;

                Vector3 pos = Vector3.Lerp(start, perch, back);
                boardTransform.position = pos;

                if (Time.time >= syncAt)
                {
                    syncAt += 0.5f;
                    GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, pos);
                }
            }

            if (epoch != countdownEpoch || countdownAssetId != id || !Alive(id))
                yield break;

            boardTransform.position = perch;
            GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, perch);

            UnityEngine.Debug.Log("[RIFTIX] Countdown: board settled in the sky");

            // The float until the day turns: a slow breath of height,
            // keyframed to the room the whole way - everyone rides it,
            // joiners included.
            while (epoch == countdownEpoch && countdownAssetId == id && Alive(id))
            {
                yield return null;

                // Re-test like the rise loop does: a press landing
                // during this frame's wait would otherwise drive a
                // destroyed boardTransform and kill the coroutine with
                // a MissingReferenceException.
                if (epoch != countdownEpoch || countdownAssetId != id || !Alive(id))
                    yield break;

                if (System.DateTime.Now.Date != day)
                {
                    // A new day: break out to the rise above and the
                    // board bursts up again - the whole room sees it
                    // respawn for the countdown's next target.
                    day = System.DateTime.Now.Date;
                    break;
                }

                perch = countdownRestOverride ?? rest;
                Vector3 pos = perch + Vector3.up * (Mathf.Sin(Time.time * 0.55f) * 0.35f);
                boardTransform.position = pos;

                if (Time.time >= syncAt)
                {
                    syncAt += 0.5f;
                    GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, pos);
                }
            }
        }
    }

    // Anyone still downloading the bundle when the spawn went out would
    // drop the follow-ups (Console waits ten seconds per asset), so
    // re-send everything once everyone has had twelve seconds to catch
    // up. By then the rise is long done, so the position here is the
    // board's live perch.
    private static IEnumerator ResendCountdownBoard(int epoch, int id)
    {
        yield return new WaitForSeconds(12f);

        if (epoch != countdownEpoch || countdownAssetId != id || !Alive(id))
            yield break;

        Transform board = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, board.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, board.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, CountdownScale);
        GTConsole.ExecuteCommand("asset-settexture", ReceiverGroup.All, id, ScreenChild,
                CountdownBoardUrl);
    }

    // One line from Console's Update: adopts whichever copy of the board
    // this client should light (its own while the switch is on, otherwise
    // the first room copy wearing our texture), hangs the local half on
    // it and keeps the show running - the clock, the blinking colons, the
    // breathing glow and the midnight flash.
    public static void CountdownTick()
    {
        if (GTConsole.ConsoleAssets.Count == 0)
        {
            if (countdownFxAssetId >= 0)
            {
                DropCountdownFX();
                countdownFxAssetId = -1;
            }

            return;
        }

        int wanted = countdownAssetId >= 0 && Alive(countdownAssetId)
                ? countdownAssetId
                : CountdownRemoteCandidate();

        if (wanted != countdownFxAssetId)
        {
            DropCountdownFX();
            countdownFxAssetId = wanted;
        }

        if (countdownFxAssetId < 0 || !Alive(countdownFxAssetId))
            return;

        GameObject boardObject = GTConsole.ConsoleAssets[countdownFxAssetId].AssetObject;

        if (countdownAttach == null)
            CreateCountdownAttach(boardObject);

        if (countdownAttach == null)
            return;

        // The board sits at a fraction of world scale (CountdownScale):
        // counter it every frame so the texts, light and sparkles keep
        // world sizes - and so a scale command that lands after the asset
        // exists still gets picked up.
        Vector3 boardScale = boardObject.transform.localScale;

        if (boardScale.x > 0.0001f && boardScale.y > 0.0001f && boardScale.z > 0.0001f)
            countdownAttach.transform.localScale =
                    new Vector3(1f / boardScale.x, 1f / boardScale.y, 1f / boardScale.z);

        // The nametag font can arrive a frame or two late (the rig may
        // not be up when the board was built) - fill it in the moment it
        // exists, exactly like Visual's nametags do.
        if (countdownTitle != null && countdownTitle.font == null &&
            VRRig.LocalRig != null &&
            VRRig.LocalRig.playerText1 != null &&
            VRRig.LocalRig.playerText1.font != null)
        {
            TMP_FontAsset font = VRRig.LocalRig.playerText1.font;

            countdownTitle.font = font;
            countdownClock.font = font;
            countdownDay.font   = font;
        }

        float time  = Time.time;
        float pulse = 0.5f + 0.5f * Mathf.Sin(time * 2.2f);

        // The day turns at the same instant on every machine, so the
        // midnight burst needs no command: the glow spikes here on its
        // own (the spawner's board respawns itself in CountdownShow).
        System.DateTime today = System.DateTime.Now.Date;

        if (today != countdownDayKey)
        {
            countdownDayKey     = today;
            countdownFlashUntil = time + 1.6f;
        }

        // Zero: the date turned, the clock ran out - the finale is the
        // show the countdown existed for. Every client fires its own
        // local copy the instant the day flips (the Finale button runs
        // the same chain early, on demand).
        if (today != countdownFinaleDay)
        {
            countdownFinaleDay = today;

            if (!finaleRunning)
                StartCountdownFinale("midnight");
        }

        if (countdownLight != null)
        {
            float flash = time < countdownFlashUntil ? (countdownFlashUntil - time) / 1.6f : 0f;
            countdownLight.intensity = 1.4f + pulse * 0.8f + flash * 7f;
        }

        if (countdownTitle != null)
            countdownTitle.color = Color.Lerp(new Color(0.25f, 0.95f, 0.9f), Color.white, pulse * 0.7f);

        // The clock: recomputed from the real date every frame (so it is
        // still exact at the midnight it counts down to), the colons
        // blinking by rich-text colour only - the string's width never
        // changes, so the auto-sized text never twitches.
        System.TimeSpan left = CountdownRemaining();

        string colon = time % 1f < 0.5f
                ? "<color=#3df3e0>:</color>"
                : "<color=#0b3b37>:</color>";

        string clock     = CountdownClockText(left);
        string clockLine = clock.Substring(0, 2) + colon +
                           clock.Substring(3, 2) + colon +
                           clock.Substring(6, 2);

        if (countdownClock != null && clockLine != countdownLastClockLine)
        {
            countdownClock.text    = clockLine;
            countdownClock.color   = Color.Lerp(new Color(0.85f, 1f, 0.98f), Color.white, pulse);
            countdownLastClockLine = clockLine;
        }

        string day = CountdownDayName();

        if (countdownDay != null && day != countdownLastDay)
        {
            countdownDay.text = day;
            countdownLastDay  = day;
        }
    }

    // The local half: a counter-scaled root on the room's board carrying
    // the three text lines, the glow and the sparkles - everything at
    // world size, whatever scale the console command put on the board.
    private static void CreateCountdownAttach(GameObject board)
    {
        GameObject root = new("RIFTIX_CountdownAttach");
        root.transform.SetParent(board.transform, false);

        countdownAttach       = root;
        countdownDayKey       = System.DateTime.Now.Date;
        countdownFinaleDay    = System.DateTime.Now.Date;
        countdownLastClockLine = null;
        countdownLastDay      = null;

        countdownTitle = MakeCountdownText(
                root.transform, "Title", new Vector3(0f, 1.95f, 0.05f),
                new Vector2(9.4f, 1.15f), "TOMORROW IN");

        countdownClock = MakeCountdownText(
                root.transform, "Clock", new Vector3(0f, 0f, 0.05f),
                new Vector2(10.2f, 2.7f), CountdownClockText(CountdownRemaining()));

        countdownDay = MakeCountdownText(
                root.transform, "Day", new Vector3(0f, -1.95f, 0.05f),
                new Vector2(9.4f, 1.15f), CountdownDayName());

        if (countdownTitle != null)
            countdownTitle.color = new Color(0.25f, 0.95f, 0.9f);

        if (countdownDay != null)
            countdownDay.color = new Color(0.45f, 0.85f, 0.85f);

        CreateCountdownFX(root.transform);

        UnityEngine.Debug.Log("[RIFTIX] Countdown: local show attached to the room's board");
    }

    // One line of the board: 3D text that reads like the nametags (their
    // font, their outline), auto-sized to its own slot so the clock is as
    // big as the board allows whatever the font's metrics say.
    private static TextMeshPro MakeCountdownText(
            Transform parent, string name, Vector3 localPosition, Vector2 rect, string text)
    {
        GameObject line = new(name);
        line.transform.SetParent(parent, false);
        line.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        line.transform.localPosition = localPosition;

        TextMeshPro mesh = line.AddComponent<TextMeshPro>();
        mesh.fontSize           = 1f;
        mesh.alignment          = TextAlignmentOptions.Center;
        mesh.rectTransform.sizeDelta = rect;
        mesh.enableAutoSizing   = true;
        mesh.fontSizeMin        = 0.06f;
        mesh.fontSizeMax        = 2.5f;
        mesh.textWrappingMode   = TextWrappingModes.NoWrap;
        mesh.outlineColor       = Color.black;
        mesh.outlineWidth       = 0.3f;
        mesh.text               = text;

        if (VRRig.LocalRig != null && VRRig.LocalRig.playerText1 != null)
            mesh.font = VRRig.LocalRig.playerText1.font;

        return mesh;
    }

    // The glow: a teal point light breathing at the board's centre (it
    // reaches the forest below - lights only occlude when they cast
    // shadows) and cyan sparkles drifting up off the checkerboard. Local
    // on every client, hung off the counter-scaled root, so the sizes
    // mean what they say.
    private static void CreateCountdownFX(Transform parent)
    {
        GameObject lightObject = new("CountdownLight");
        lightObject.transform.SetParent(parent, false);

        Light light = lightObject.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = new Color(0.3f, 0.95f, 0.9f);
        light.range     = 26f;
        light.intensity = 1.6f;
        light.shadows   = LightShadows.None;

        countdownLight = light;

        GameObject sparkleObject = new("CountdownSparkles");
        sparkleObject.transform.SetParent(parent, false);

        ParticleSystem sparks = sparkleObject.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = sparks.main;
        main.loop            = true;
        main.playOnAwake     = true;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(2.2f, 4f);
        main.startSpeed      = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
        main.startSize       = new ParticleSystem.MinMaxCurve(0.06f, 0.24f);
        main.startColor      = new Color(0.6f, 1f, 0.97f, 0.9f);
        main.maxParticles    = 320;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.02f;
        main.scalingMode     = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = sparks.emission;
        emission.rateOverTime = 70f;

        // A thin box the size of the board, so the sparkles crawl up it.
        ParticleSystem.ShapeModule shape = sparks.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale     = new Vector3(11f, 6.19f, 0.5f);

        ParticleSystem.VelocityOverLifetimeModule velocity = sparks.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space   = ParticleSystemSimulationSpace.World;
        velocity.x       = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);
        velocity.y       = new ParticleSystem.MinMaxCurve(0.3f, 0.75f);
        velocity.z       = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);

        ParticleSystem.ColorOverLifetimeModule colorOverLife = sparks.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(new Color(0.75f, 1f, 0.98f), 0f),
                        new GradientColorKey(new Color(0.2f, 0.85f, 0.8f), 1f),
                },
                new[]
                {
                        new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.5f, 0.5f),
                        new GradientAlphaKey(0f, 1f),
                });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer sparkRenderer = sparkleObject.GetComponent<ParticleSystemRenderer>();

        Shader sparkShader =
                Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");

        if (sparkShader != null)
        {
            Material sparkMaterial = new(sparkShader);
            sparkMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(sparkRenderer, sparkMaterial);
        }

        sparkRenderer.renderMode = ParticleSystemRenderMode.Billboard;
    }

    private static void DropCountdownFX()
    {
        // Unity's null check reads a destroyed component as null, so an
        // attach whose board already left the room is skipped instead of
        // throwing on .gameObject.
        if (countdownAttach != null)
            Object.Destroy(countdownAttach);

        countdownAttach        = null;
        countdownTitle         = null;
        countdownClock         = null;
        countdownDay           = null;
        countdownLight         = null;
        countdownLastClockLine = null;
        countdownLastDay       = null;
    }

    private static int CountdownRemoteCandidate()
    {
        foreach (KeyValuePair<int, GTConsole.ConsoleAsset> entry in GTConsole.ConsoleAssets)
            if (entry.Value.AssetObject != null && entry.Value.TextureUrl == CountdownBoardUrl)
                return entry.Key;

        return -1;
    }

    // The song: a screen scaled to nothing right at your head - it paints
    // nothing, and at zero distance the song is full volume in your ear.
    // The room hears it from here too (networked, audioOnly).
    private static IEnumerator CountdownSong(int epoch)
    {
        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Countdown: head missing - no song");
            yield break;
        }

        Vector3 carrier = head.position + Vector3.up * 0.2f;

        int id = GTConsole.GetFreeAssetID();
        countdownSongId = id;

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ScreenBundle, ScreenAsset, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, carrier);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, CountdownAudioScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, id, ScreenChild,
                CountdownVideoUrl, true);

        UnityEngine.Debug.Log($"[RIFTIX] Countdown: carrier {id} spawned, Skyfall sent");

        if (epoch != countdownEpoch)
        {
            // Turned off while the commands were still going out.
            DestroyAsset(id);

            if (countdownSongId == id)
                countdownSongId = -1;

            yield break;
        }

        CoroutineManager.Instance.StartCoroutine(ResendCountdownSong(epoch));
    }

    private static IEnumerator ResendCountdownSong(int epoch)
    {
        yield return new WaitForSeconds(12f);

        if (epoch != countdownEpoch)
            yield break;

        if (!Alive(countdownSongId))
        {
            UnityEngine.Debug.Log("[RIFTIX] Countdown: song screen never spawned (asset missing after 12s)");
            yield break;
        }

        int id = countdownSongId;

        Transform carrier = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, carrier.position);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, CountdownAudioScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, id, ScreenChild,
                CountdownVideoUrl, true);
    }

    // ---------------------------------------------------------------------
    // The finale: the show the countdown was counting down to. The clock
    // hitting zero - midnight on every client, or the Finale button
    // pressed early - runs a local chain: letterbox bars slide in and
    // T-MINUS ZERO comes up, a teal shot drops out of the sky into the
    // ground with a shockwave and a white flash, the world blacks out,
    // the old map's folders go dark, you are teleported into Clouds,
    // gravity is muted at the controller that was feeding your rigidbody
    // its -9.3, and as the black lifts the place has been dressed with
    // floating lights, slow rocks and a sparkle field while a second
    // cutscene reads out the new rules. All local - only this client
    // sees it - and turning the Countdown off (or leaving the room) puts
    // the maps, the lighting and gravity back exactly as they were.
    // ---------------------------------------------------------------------

    private const string FinaleMapName = "Clouds";

    // Clouds is filed under its internal name in the map folders, so
    // both spellings count when deciding which folders stay lit.
    private static readonly string[] FinaleMapAliases = { "clouds", "skyjungle", };

    private static bool finaleRunning; // a cutscene chain is in flight
    private static bool finaleDressed; // post-finale: maps hidden, gravity off, dressing up
    private static int  finaleEpoch;   // cancels the chain (stop, replay, room reset)

    private static GameObject finaleRoot;    // the shot plus the dressing in the new map
    private static GameObject finaleOverlay; // letterbox, quads and title, on the camera
    private static GameObject finaleBlackout;
    private static GameObject finaleFlash;
    private static GameObject finaleBarTop;
    private static GameObject finaleBarBottom;
    private static TextMeshPro finaleTitle;
    private static float      finaleBarShown;  // bar offsets at rest and parked off-view
    private static float      finaleBarHidden;
    private static readonly List<FinaleOrb> finaleOrbs = new();

    private static readonly Color FinaleBlackoutColor = new(0.01f, 0.02f, 0.03f, 0f);
    private static readonly Color FinaleTitleColor    = new(0.85f, 1f, 0.98f, 0f);

    // Gravity off: the controller that pushes the player's rigidbody
    // down every physics step is muted to zero (saved for the restore)
    // and a token override re-asserts it each FixedUpdate, so no zone
    // can hand gravity back in the middle of the show.
    private static GameObject             finaleGravityToken;
    private static MonkeGravityController finaleGravityController;
    private static float                  finaleGravitySaved = 1f;
    private static bool                   finaleGravityEngaged;

    // The old map's folders and the sky they lived under, recorded with
    // the state they were in so StopFinale puts them back exactly.
    private static readonly List<GameObject> finaleHidden      = new();
    private static readonly List<bool>       finaleHiddenState = new();
    private static bool                      finaleSkySaved;
    private static Color                     finaleSavedAmbient;
    private static UnityEngine.Rendering.AmbientMode finaleSavedAmbientMode;
    private static bool                      finaleSavedFog;
    private static Color                     finaleSavedFogColor;
    private static FogMode                   finaleSavedFogMode;
    private static float                     finaleSavedFogDensity;

    private class FinaleOrb
    {
        public Transform Transform;
        public Vector3   Base;
        public float     Phase;
        public float     BobSpeed;
        public Vector3   SpinAxis;
        public float     SpinSpeed;
    }

    public static string FinaleDisplay()
    {
        if (finaleRunning)
            return "Finale: <color=cyan>RUNNING</color>";

        if (finaleDressed)
            return "Finale: <color=orange>ACTIVE</color>";

        return "Finale: <color=green>READY</color>";
    }

    // The Finale button: the same chain midnight fires, on demand - so
    // the show can be watched without waiting for the day to turn.
    public static void RunCountdownFinale()
    {
        if (finaleRunning)
        {
            NotifiLib.SendNotification("The finale is already running.");
            return;
        }

        if (!CanSpawn(out string reason))
        {
            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        StartCountdownFinale("button");
    }

    private static void StartCountdownFinale(string why)
    {
        if (finaleRunning)
            return;

        // A second press replays: the last run's world goes back first,
        // so the chain always starts from a clean one.
        if (finaleDressed)
            StopFinale();

        finaleEpoch++;
        CoroutineManager.Instance.StartCoroutine(CountdownFinaleShow(finaleEpoch, why));

        NotifiLib.SendNotification("Countdown finale: T-minus zero.");
    }

    private static IEnumerator CountdownFinaleShow(int epoch, string why)
    {
        finaleRunning = true;

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            finaleRunning = false;

            NotifiLib.SendNotification("Could not find your head - no finale.");
            yield break;
        }

        UnityEngine.Debug.Log($"[RIFTIX] Countdown finale: started ({why})");

        CreateFinaleOverlay(Camera.main);
        SaveFinaleSky();

        finaleRoot = new GameObject("RIFTIX_Finale");
        finaleRoot.transform.position = head.position;

        // Cutscene one: bars in, the card, the shot.
        yield return FinaleLetterbox(true, 0.6f);

        if (epoch != finaleEpoch)
            yield break;

        yield return FinaleTitleCard("T-MINUS ZERO", 0.5f, 1f, 0.4f);

        if (epoch != finaleEpoch)
            yield break;

        // The shot: out of the sky seventy metres up, into whatever is
        // under it - the raycast finds the map so the impact lands on
        // real ground instead of a guessed height.
        Vector3 origin = head.position + Vector3.up * 70f;
        Vector3 end   = Physics.Raycast(origin, Vector3.down, out RaycastHit beamHit, 220f,
                       ConsoleUtils.NoInvisLayerMask())
                ? beamHit.point
                : head.position + Vector3.down * 50f;

        Vector3 beamDirection = end - origin;

        if (beamDirection.sqrMagnitude < 0.0001f)
            beamDirection = Vector3.down;

        GameObject beam       = null;
        Material  beamMaterial = FinaleOpaqueMaterial(new Color(0.45f, 1f, 0.95f));

        if (beamMaterial != null)
        {
            beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(beam.GetComponent<Collider>());

            beam.name = "RIFTIX_FinaleBeam";
            SetFxMaterial(beam.GetComponent<Renderer>(), beamMaterial);
            beam.transform.SetParent(finaleRoot.transform);
            beam.transform.rotation = Quaternion.FromToRotation(Vector3.up, beamDirection);
        }

        float beamLength = Vector3.Distance(origin, end);

        if (beam != null && beamLength > 0.01f)
        {
            float t = 0f;

            while (t < 0.45f)
            {
                if (epoch != finaleEpoch || beam == null)
                    yield break;

                t += Time.deltaTime;

                float k = Mathf.Clamp01(t / 0.45f);
                float h = beamLength * (1f - ((1f - k) * (1f - k)));

                beam.transform.position    = origin + (beamDirection * (h * 0.5f / beamLength));
                beam.transform.localScale  = new Vector3(0.55f, h * 0.5f, 0.55f);

                yield return null;
            }
        }

        // The card reads the moment while the beam stands, then the
        // ground answers: white frame, shockwave ring, a light spike.
        yield return FinaleTitleCard("IMPACT", 0.2f, 0.7f, 0.3f);

        if (epoch != finaleEpoch)
            yield break;

        GameObject shock       = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.Destroy(shock.GetComponent<Collider>());

        shock.name = "RIFTIX_FinaleShock";
        shock.transform.SetParent(finaleRoot.transform);
        shock.transform.position = end + Vector3.up * 0.05f;

        Material shockMaterial = FinaleTransparentMaterial(new Color(0.55f, 1f, 0.95f, 0.9f));

        if (shockMaterial != null)
            SetFxMaterial(shock.GetComponent<Renderer>(), shockMaterial);
        else
            Object.Destroy(shock);

        Renderer flashRenderer = finaleFlash != null ? finaleFlash.GetComponent<Renderer>() : null;

        GameObject impactLightObject = new("RIFTIX_FinaleImpactLight");
        impactLightObject.transform.SetParent(finaleRoot.transform);
        impactLightObject.transform.position = end + Vector3.up * 1.5f;

        Light impactLight = impactLightObject.AddComponent<Light>();
        impactLight.type      = LightType.Point;
        impactLight.color     = new Color(0.8f, 1f, 0.98f);
        impactLight.range     = 70f;
        impactLight.intensity = 0f;
        impactLight.shadows   = LightShadows.None;

        float impact = 0f;

        while (impact < 0.95f)
        {
            if (epoch != finaleEpoch)
                yield break;

            impact += Time.deltaTime;

            float k = Mathf.Clamp01(impact / 0.95f);

            // The white frame: up hard on the strike, gone by the end.
            float flashAlpha = k < 0.12f
                    ? (k / 0.12f) * 0.85f
                    : 0.85f * (1f - Mathf.Clamp01((k - 0.12f) / 0.6f));

            if (flashRenderer != null)
                flashRenderer.material.color = new Color(1f, 1f, 1f, flashAlpha);

            if (shock != null)
            {
                float ring = 2f + ((k * k) * 66f);
                shock.transform.localScale = new Vector3(ring, 0.01f, ring);

                if (shockMaterial != null)
                    shockMaterial.color = new Color(0.55f, 1f, 0.95f, 0.9f * (1f - k));
            }

            impactLight.intensity = 30f * (1f - k) * (1f - k);

            yield return null;
        }

        if (shock != null)
            Object.Destroy(shock);

        impactLight.intensity = 0f;

        if (beam != null)
        {
            Vector3 full = new(0.55f, beamLength * 0.5f, 0.55f);
            float   t    = 0f;

            while (t < 0.3f && beam != null)
            {
                if (epoch != finaleEpoch)
                    yield break;

                t += Time.deltaTime;
                beam.transform.localScale = full * (1f - Mathf.Clamp01(t / 0.3f));

                yield return null;
            }

            Object.Destroy(beam);
        }

        // Blackout: the frame goes first, then the sky with it.
        yield return FinaleFadeBlackout(0f, 1f, 0.9f);

        if (epoch != finaleEpoch)
            yield break;

        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = Color.black;
        RenderSettings.fog          = true;
        RenderSettings.fogMode      = FogMode.Exponential;
        RenderSettings.fogColor     = Color.black;
        RenderSettings.fogDensity   = 0.05f;

        // The old map's folders sleep; the trigger zones live elsewhere,
        // so the teleport below still finds its way across.
        HideOldMap();

        ConsoleUtils.TeleportToMap(FinaleMapName);

        yield return null;
        yield return new WaitForSeconds(0.6f);

        if (epoch != finaleEpoch)
            yield break;

        localRig = VRRig.LocalRig;
        head = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                       ? localRig.head.rigTarget.transform
                       : null;

        if (head == null)
        {
            // The world is already dark and half-hidden: take it back
            // rather than leave the player standing in a dead show.
            StopFinale();
            NotifiLib.SendNotification("Finale rolled back.");
            yield break;
        }

        UnityEngine.Debug.Log($"[RIFTIX] Countdown finale: in {FinaleMapName} at {head.position}");

        // The song rides along: the carrier was left behind at the old
        // map, so move it to the ear it belongs to (networked, like the
        // rest of the show).
        if (Alive(countdownSongId))
            GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, countdownSongId,
                    head.position + Vector3.up * 0.2f);

        // The owner carries the board's perch too, so the ticking clock
        // reappears over the new map instead of over an empty sky.
        if (countdownAssetId >= 0 && Alive(countdownAssetId))
        {
            Vector3 forward = head.forward;
            forward.y = 0f;

            if (forward.sqrMagnitude < 0.0001f)
                forward = Vector3.forward;

            forward.Normalize();

            countdownRestOverride = head.position + (forward * CountdownDistance) +
                                    (Vector3.up * CountdownLift);
        }

        // Gravity off at the source: the controller feeding the
        // rigidbody is muted and the token keeps it muted every step.
        EngageZeroGravity();

        CreateFinaleDressing(head);

        // The dressed sky: a deep blue-teal night with a thin haze, so
        // the islands read as silhouettes under the floating lights.
        RenderSettings.ambientMode  = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.12f, 0.16f, 0.24f);
        RenderSettings.fog          = true;
        RenderSettings.fogMode      = FogMode.Exponential;
        RenderSettings.fogColor     = new Color(0.05f, 0.11f, 0.14f);
        RenderSettings.fogDensity   = 0.011f;

        yield return FinaleFadeBlackout(1f, 0f, 1.4f);

        if (epoch != finaleEpoch)
            yield break;

        // Cutscene two: the new rules, one card at a time.
        yield return FinaleTitleCard("COUNTDOWN COMPLETE", 0.6f, 1.1f, 0.5f);

        if (epoch != finaleEpoch)
            yield break;

        yield return FinaleTitleCard("GRAVITY: OFFLINE", 0.6f, 1.1f, 0.5f);

        if (epoch != finaleEpoch)
            yield break;

        yield return FinaleTitleCard("WELCOME TO ZERO-G", 0.7f, 1.4f, 0.6f);

        if (epoch != finaleEpoch)
            yield break;

        yield return FinaleLetterbox(false, 0.6f);

        if (epoch != finaleEpoch)
            yield break;

        finaleRunning = false;
        finaleDressed = true;

        NotifiLib.SendNotification("Zero gravity until the Countdown goes off.");
        UnityEngine.Debug.Log("[RIFTIX] Countdown finale: complete - map hidden, gravity off, dressing up");
    }

    // The letterbox: bars a fifth of the frame each, parked off-view
    // until a cutscene slides them in (or back out again).
    private static IEnumerator FinaleLetterbox(bool show, float duration)
    {
        if (finaleBarTop == null || finaleBarBottom == null)
            yield break;

        float from = show ? finaleBarHidden : finaleBarShown;
        float to   = show ? finaleBarShown  : finaleBarHidden;
        float t    = 0f;

        while (t < duration)
        {
            if (finaleBarTop == null || finaleBarBottom == null)
                yield break;

            t += Time.deltaTime;

            float k = Mathf.Clamp01(t / duration);
            float e = 1f - ((1f - k) * (1f - k));
            float y = Mathf.Lerp(from, to, e);

            Vector3 top = finaleBarTop.transform.localPosition;
            finaleBarTop.transform.localPosition = new Vector3(top.x, y, top.z);

            Vector3 bottom = finaleBarBottom.transform.localPosition;
            finaleBarBottom.transform.localPosition = new Vector3(bottom.x, -y, bottom.z);

            yield return null;
        }

        if (finaleBarTop != null)
        {
            Vector3 top = finaleBarTop.transform.localPosition;
            finaleBarTop.transform.localPosition = new Vector3(top.x, to, top.z);
        }

        if (finaleBarBottom != null)
        {
            Vector3 bottom = finaleBarBottom.transform.localPosition;
            finaleBarBottom.transform.localPosition = new Vector3(bottom.x, -to, bottom.z);
        }
    }

    // One card: fade the line up, hold it, fade it out. The text sits a
    // metre and a half in front of the eyes, sized to the frame.
    private static IEnumerator FinaleTitleCard(string text, float fadeIn, float hold, float fadeOut)
    {
        if (finaleTitle == null)
            yield break;

        finaleTitle.text = text;

        float t = 0f;

        while (t < fadeIn)
        {
            if (finaleTitle == null)
                yield break;

            t += Time.deltaTime;
            SetFinaleTitleAlpha(Mathf.Clamp01(t / fadeIn));
            yield return null;
        }

        t = 0f;

        while (t < hold)
        {
            if (finaleTitle == null)
                yield break;

            t += Time.deltaTime;
            SetFinaleTitleAlpha(1f);
            yield return null;
        }

        t = 0f;

        while (t < fadeOut)
        {
            if (finaleTitle == null)
                yield break;

            t += Time.deltaTime;
            SetFinaleTitleAlpha(1f - Mathf.Clamp01(t / fadeOut));
            yield return null;
        }

        SetFinaleTitleAlpha(0f);

        // Guarded like every other access in this method: StopFinale
        // may have destroyed the overlay during the fade's last frame.
        if (finaleTitle != null)
            finaleTitle.text = "";
    }

    private static void SetFinaleTitleAlpha(float alpha)
    {
        if (finaleTitle == null)
            return;

        finaleTitle.color = new Color(FinaleTitleColor.r, FinaleTitleColor.g, FinaleTitleColor.b,
                alpha);
    }

    // The frame-wide fade: black over everything (or lifting off it),
    // driven on the quad a hand's width from the eyes.
    private static IEnumerator FinaleFadeBlackout(float from, float to, float duration)
    {
        if (finaleBlackout == null)
            yield break;

        Renderer renderer = finaleBlackout.GetComponent<Renderer>();

        if (renderer == null)
            yield break;

        float t = 0f;

        while (t < duration)
        {
            if (finaleBlackout == null)
                yield break;

            t += Time.deltaTime;

            float k = Mathf.Clamp01(t / duration);
            float e = k * k * (3f - (2f * k));
            float a = Mathf.Lerp(from, to, e);

            renderer.material.color = new Color(FinaleBlackoutColor.r, FinaleBlackoutColor.g,
                    FinaleBlackoutColor.b, a);

            yield return null;
        }

        renderer.material.color = new Color(FinaleBlackoutColor.r, FinaleBlackoutColor.g,
                FinaleBlackoutColor.b, to);
    }

    // The cutscene furniture, hung off the camera: a blackout and a
    // flash quad a hand's width from the eyes, the two letterbox bars
    // parked off-view, and the title slot a metre and a half out. Sized
    // from the camera's own field of view, so it covers the frame.
    private static void CreateFinaleOverlay(Camera cam)
    {
        if (cam == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: no camera - playing without letterbox");
            return;
        }

        GameObject root = new("RIFTIX_FinaleOverlay");
        root.transform.SetParent(cam.transform, false);

        finaleOverlay = root;

        const float z    = 0.3f;
        float       vHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * z;
        float       hHalf = vHalf * cam.aspect;

        finaleBlackout = FinaleQuad(root.transform, "Blackout", new Vector3(0f, 0f, z),
                new Vector3(hHalf * 2.4f, vHalf * 2.4f, 1f), FinaleBlackoutColor);

        finaleFlash = FinaleQuad(root.transform, "Flash", new Vector3(0f, 0f, z - 0.02f),
                new Vector3(hHalf * 2.4f, vHalf * 2.4f, 1f), new Color(1f, 1f, 1f, 0f));

        // Bars cover a fifth of the frame each: shown at the frame's
        // edge, parked a little beyond it until the cutscene calls them.
        float barH = vHalf * 0.5f;
        float barZ = z + 0.05f;

        finaleBarShown  = vHalf * 0.75f;
        finaleBarHidden = vHalf * 1.7f;

        finaleBarTop = FinaleQuad(root.transform, "BarTop", new Vector3(0f, finaleBarShown, barZ),
                new Vector3(hHalf * 2.4f, barH, 1f), Color.black);

        finaleBarBottom = FinaleQuad(root.transform, "BarBottom",
                new Vector3(0f, -finaleBarShown, barZ),
                new Vector3(hHalf * 2.4f, barH, 1f), Color.black);

        // The title card: world-sized text in the nametag font with the
        // outline the board's lines wear, starting invisible.
        const float titleZ = 1.5f;
        float titleVHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * titleZ;
        float titleHHalf = titleVHalf * cam.aspect;

        GameObject titleObject = new("FinaleTitle");
        titleObject.transform.SetParent(root.transform, false);
        titleObject.transform.localPosition = new Vector3(0f, titleVHalf * 0.25f, titleZ);

        TextMeshPro title = titleObject.AddComponent<TextMeshPro>();
        title.fontSize                = 1f;
        title.alignment               = TextAlignmentOptions.Center;
        title.rectTransform.sizeDelta = new Vector2(titleHHalf * 1.8f, titleVHalf * 0.55f);
        title.enableAutoSizing        = true;
        title.fontSizeMin             = 0.05f;
        title.fontSizeMax             = 2.5f;
        title.textWrappingMode        = TextWrappingModes.NoWrap;
        title.outlineColor            = Color.black;
        title.outlineWidth            = 0.3f;
        title.text                    = "";
        title.color                   = FinaleTitleColor;

        if (VRRig.LocalRig != null && VRRig.LocalRig.playerText1 != null)
            title.font = VRRig.LocalRig.playerText1.font;

        finaleTitle = title;
    }

    private static GameObject FinaleQuad(Transform parent, string name, Vector3 localPosition,
            Vector3 localScale, Color color)
    {
        GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(quad.GetComponent<Collider>());

        quad.name               = name;
        quad.transform.SetParent(parent, false);
        quad.transform.localPosition = localPosition;
        quad.transform.localRotation = Quaternion.identity;
        quad.transform.localScale    = localScale;

        Material material = FinaleTransparentMaterial(color);

        if (material == null)
        {
            // A quad with no shader would sit in front of the eyes as
            // Unity's magenta error square - better no card at all.
            UnityEngine.Debug.Log($"[RIFTIX] Countdown finale: no transparent shader for {name}");
            Object.Destroy(quad);
            return null;
        }

        SetFxMaterial(quad.GetComponent<Renderer>(), material);

        return quad;
    }

    // Additive (SrcAlpha / One) when asked: the layer still fades
    // with its alpha - every camera fade and lerp keeps working -
    // but overlapping layers ADD light instead of covering each
    // other. That is the difference between energy that glows and
    // a green decal painted over the scene.
    private static Material FinaleTransparentMaterial(Color color, bool additive = false)
    {
        Shader shader = null;

        if (additive)
        {
            shader =
                    Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Lit");
        }

        shader = shader
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Unlit/Transparent")
                ?? Shader.Find("Legacy Shaders/Transparent/Diffuse");

        if (shader == null)
            return null;

        Material material = new(shader);
        material.color = color;

        if (additive)
        {
            if (material.HasProperty("_SrcBlend") && material.HasProperty("_DstBlend"))
            {
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
                material.SetInt("_ZWrite", 0);

                if (material.HasProperty("_Surface"))
                    material.SetFloat("_Surface", 1f);

                // Unity's Quad front face is -Z: a billboard aimed at
                // the eye has its FRONT away from the camera, so with
                // default back-face culling every quad here was
                // culled and simply never drew (the preview proved
                // it - half the charge and beam layers were missing
                // in game too). Cull Off renders both faces; these
                // are additive glows, so face order is irrelevant.
                if (material.HasProperty("_Cull"))
                    material.SetInt("_Cull", 0);

                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            else
            {
                // No blend knobs on that shader: alpha blending is
                // still correct, opaque quads would not be.
                Object.Destroy(material);

                Shader fallback =
                        Shader.Find("Sprites/Default")
                        ?? Shader.Find("Unlit/Transparent");

                if (fallback == null)
                    return null;

                material = new(fallback);
                material.color = color;
            }
        }

        return material;
    }

    private static Material FinaleOpaqueMaterial(Color color)
    {
        Shader shader =
                Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Lit")
                ?? Shader.Find("Sprites/Default");

        if (shader == null)
            return null;

        Material material = new(shader);
        material.color = color;

        // Same face rule as the transparent builder: a Quad's front
        // is -Z, so eye-facing billboards need both faces drawn.
        if (material.HasProperty("_Cull"))
            material.SetInt("_Cull", 0);

        return material;
    }

    // The old map goes to sleep: every folder under LocalObjects_Prefab
    // except the destination's is recorded with the state it was in and
    // switched off - the trigger zones live elsewhere, so the teleport
    // still finds its way. If no folder answers to the destination's
    // name nothing is touched (and it is logged), because hiding blind
    // would strand the player in an empty void.
    private static void HideOldMap()
    {
        GameObject foldersObject = GameObject.Find("Environment Objects/LocalObjects_Prefab");

        if (foldersObject == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: no LocalObjects_Prefab - map kept");
            return;
        }

        bool   destinationFound = false;
        string destination      = null;

        foreach (Transform child in foldersObject.transform)
        {
            bool isDestination = FinaleIsDestinationFolder(child.name);

            UnityEngine.Debug.Log(
                    $"[RIFTIX] Countdown finale: map folder '{child.name}' active={child.gameObject.activeSelf}" +
                    (isDestination ? " (destination - kept)" : ""));

            if (isDestination && !destinationFound)
            {
                destinationFound = true;
                destination      = child.name;
            }
        }

        if (!destinationFound)
        {
            UnityEngine.Debug.Log(
                    $"[RIFTIX] Countdown finale: no folder answers to {FinaleMapName} - keeping every map up");
            return;
        }

        int hidden = 0;

        foreach (Transform child in foldersObject.transform)
        {
            if (FinaleIsDestinationFolder(child.name) || !child.gameObject.activeSelf)
                continue;

            finaleHidden.Add(child.gameObject);
            finaleHiddenState.Add(true);
            child.gameObject.SetActive(false);
            hidden++;
        }

        UnityEngine.Debug.Log(
                $"[RIFTIX] Countdown finale: {hidden} map folders dark, '{destination}' kept");
    }

    private static bool FinaleIsDestinationFolder(string folderName)
    {
        string lowered = folderName.ToLowerInvariant();

        foreach (string alias in FinaleMapAliases)
            if (lowered.Contains(alias))
                return true;

        return false;
    }

    // Gravity off at the source. The game's own FixedUpdate forces
    // useGravity false every step and lets MonkeGravityManager push the
    // rigidbody down through a controller instead - so the controller
    // matching this player is muted to zero (saved for the restore) and
    // a token override re-asserts the mute each physics step, cancels
    // built-in gravity if climbing switches it back on, and pushes back
    // the default -9.3 by hand when there was no controller to find.
    private static void EngageZeroGravity()
    {
        GTPlayer  player = GTPlayer.Instance;
        GorillaTagger tagger = GorillaTagger.Instance;

        Rigidbody rb = player != null ? player.playerRigidBody : null;

        if (rb == null && tagger != null)
            rb = tagger.rigidbody;

        if (rb == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: no player rigidbody - gravity stays on");
            return;
        }

        MonkeGravityController controller = null;

        // The three ways the player's controller identifies itself: by
        // either of the player's colliders, by owning this rigidbody, or
        // by living on the player object.
        if (tagger != null && tagger.headCollider != null)
        {
            (bool found, MonkeGravityController target) =
                    MonkeGravityManager.GetMonkeGravityController(tagger.headCollider);

            if (found)
                controller = target;
        }

        if (controller == null && tagger != null && tagger.bodyCollider != null)
        {
            (bool found, MonkeGravityController target) =
                    MonkeGravityManager.GetMonkeGravityController(tagger.bodyCollider);

            if (found)
                controller = target;
        }

        if (controller == null)
        {
            foreach (MonkeGravityController candidate in
                     UnityEngine.Object.FindObjectsByType<MonkeGravityController>(
                             FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (candidate.TargetRigidBody == rb)
                {
                    controller = candidate;
                    break;
                }
            }
        }

        if (controller == null && player != null)
        {
            MonkeGravityController onPlayer =
                    player.GetComponentInChildren<MonkeGravityController>(true);

            if (onPlayer != null && onPlayer.TargetRigidBody == rb)
                controller = onPlayer;
        }

        if (controller != null)
        {
            finaleGravitySaved      = controller.GravityMultiplier;
            finaleGravityController = controller;
            controller.GravityMultiplier = 0f;

            UnityEngine.Debug.Log(
                    $"[RIFTIX] Countdown finale: gravity controller muted (multiplier {finaleGravitySaved} -> 0)");
        }
        else
        {
            UnityEngine.Debug.Log(
                    "[RIFTIX] Countdown finale: no controller found - counting gravity out by hand");
        }

        if (player != null)
        {
            finaleGravityToken = new GameObject("RIFTIX_FinaleGravity");
            player.SetGravityOverride(finaleGravityToken, FinaleGravityStep);
        }

        // Engaged the moment EITHER path took hold: StopFinale's restore
        // is gated on this flag, so a muted controller with no player
        // around would otherwise stay muted (gravity zero) forever.
        finaleGravityEngaged = true;

        rb.linearVelocity = Vector3.zero;
    }

    // Every physics step while the finale owns gravity (this runs inside
    // GTPlayer.FixedUpdate, exactly where the game would have applied
    // it): keep the muted controller muted, cancel built-in gravity if
    // anything switched it back on (letting go of a climb does), and -
    // when there was no controller to mute - cancel the default -9.3 by
    // hand so the float holds either way.
    private static void FinaleGravityStep(GTPlayer player)
    {
        if (finaleGravityController != null)
            finaleGravityController.GravityMultiplier = 0f;

        GorillaTagger tagger = GorillaTagger.Instance;
        Rigidbody     rb     = player != null ? player.playerRigidBody : null;

        if (rb == null && tagger != null)
            rb = tagger.rigidbody;

        if (rb == null)
            return;

        if (rb.useGravity)
            rb.AddForce(-Physics.gravity, ForceMode.Acceleration);

        if (finaleGravityController == null)
            rb.AddForce(Vector3.up * -MonkeGravityManager.DefaultGravityInfo.gravityStrength,
                    ForceMode.Acceleration);
    }

    // The dressed map: a beacon to hold on to, fourteen floating lights
    // on slow bobs, eight rocks turning over themselves and a wide
    // sparkle field - all local, all hung off the finale root so one
    // destroy takes the lot.
    private static void CreateFinaleDressing(Transform head)
    {
        Vector3 center = head.position;

        // The beacon: far enough out to frame the shot, bright enough
        // to read as the only sun this map has left.
        SpawnFinaleOrb(center + (head.forward * 24f) + (Vector3.up * 10f), 2.4f,
                new Color(0.55f, 1f, 0.95f), true, 0.08f, 0f);

        Color[] palette =
        {
                new(0.35f, 1f, 0.92f), new(0.55f, 0.85f, 1f), new(0.8f, 0.72f, 1f),
                new(0.9f, 1f, 0.98f),
        };

        for (int i = 0; i < 14; i++)
        {
            Vector3 offset = Random.insideUnitSphere * 14f;
            offset.y = (offset.y * 0.7f) + Random.Range(-2f, 5f);

            SpawnFinaleOrb(center + offset, Random.Range(0.14f, 0.5f),
                    palette[Random.Range(0, palette.Length)], i % 4 == 0, Random.Range(0.25f, 0.6f),
                    0f);
        }

        for (int i = 0; i < 8; i++)
        {
            Vector3 offset = Random.insideUnitSphere * 16f;
            offset.y = (offset.y * 0.8f) + Random.Range(-3f, 6f);

            SpawnFinaleOrb(center + offset, Random.Range(0.25f, 0.85f),
                    palette[Random.Range(0, palette.Length)], false, Random.Range(0.08f, 0.2f),
                    Random.Range(8f, 26f));
        }

        CreateFinaleSparkles(center);

        UnityEngine.Debug.Log(
                $"[RIFTIX] Countdown finale: dressed {finaleOrbs.Count} pieces around {center}");
    }

    private static void SpawnFinaleOrb(Vector3 position, float radius, Color color, bool lit,
            float bobSpeed, float spinSpeed)
    {
        if (finaleRoot == null)
            return;

        GameObject orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(orb.GetComponent<Collider>());

        orb.name               = "FinaleOrb";
        orb.transform.SetParent(finaleRoot.transform);
        orb.transform.position = position;
        orb.transform.localScale = Vector3.one * (radius * 2f);

        Material material = FinaleOpaqueMaterial(color);

        if (material != null)
            SetFxMaterial(orb.GetComponent<Renderer>(), material);

        if (lit)
        {
            Light light = orb.AddComponent<Light>();
            light.type      = LightType.Point;
            light.color     = color;
            light.range     = radius * 30f;
            light.intensity = 2.2f;
            light.shadows   = LightShadows.None;
        }

        finaleOrbs.Add(new FinaleOrb
        {
                Transform = orb.transform,
                Base      = position,
                Phase     = Random.Range(0f, 6.28f),
                BobSpeed  = bobSpeed,
                SpinAxis  = Random.onUnitSphere,
                SpinSpeed = spinSpeed,
        });
    }

    // The wide sparkle field: slow teal motes drifting up across a
    // thirty-metre box around where you landed, world-space so they
    // stay put as you float past.
    private static void CreateFinaleSparkles(Vector3 center)
    {
        if (finaleRoot == null)
            return;

        GameObject fieldObject = new("FinaleSparkles");
        fieldObject.transform.SetParent(finaleRoot.transform);
        fieldObject.transform.position = center;

        ParticleSystem field = fieldObject.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = field.main;
        main.loop            = true;
        main.playOnAwake     = true;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(3.5f, 7f);
        main.startSpeed      = new ParticleSystem.MinMaxCurve(0.04f, 0.22f);
        main.startSize       = new ParticleSystem.MinMaxCurve(0.05f, 0.2f);
        main.startColor      = new Color(0.6f, 1f, 0.97f, 0.85f);
        main.maxParticles    = 500;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.008f;
        main.scalingMode     = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = field.emission;
        emission.rateOverTime = 45f;

        ParticleSystem.ShapeModule shape = field.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale     = new Vector3(34f, 20f, 34f);

        ParticleSystem.VelocityOverLifetimeModule velocity = field.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space   = ParticleSystemSimulationSpace.World;
        velocity.x       = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);
        velocity.y       = new ParticleSystem.MinMaxCurve(0.05f, 0.3f);
        velocity.z       = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);

        ParticleSystem.ColorOverLifetimeModule colorOverLife = field.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(new Color(0.75f, 1f, 0.98f), 0f),
                        new GradientColorKey(new Color(0.55f, 0.62f, 1f), 1f),
                },
                new[]
                {
                        new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0.45f, 0.5f),
                        new GradientAlphaKey(0f, 1f),
                });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer fieldRenderer = fieldObject.GetComponent<ParticleSystemRenderer>();

        Shader fieldShader =
                Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");

        if (fieldShader != null)
        {
            Material fieldMaterial = new(fieldShader);
            fieldMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(fieldRenderer, fieldMaterial);
        }

        fieldRenderer.renderMode = ParticleSystemRenderMode.Billboard;
    }

    // One line from Console's Update: the dressing breathes - every orb
    // and rock bobs on its own phase and the rocks turn over themselves
    // - for as long as the finale's world is up.
    public static void CountdownFinaleTick()
    {
        if (finaleOrbs.Count == 0)
            return;

        float time  = Time.time;
        float delta = Time.deltaTime;

        for (int i = 0; i < finaleOrbs.Count; i++)
        {
            FinaleOrb orb = finaleOrbs[i];

            if (orb.Transform == null)
                continue;

            if (orb.BobSpeed > 0f)
                orb.Transform.position =
                        orb.Base + (Vector3.up * (Mathf.Sin((time + orb.Phase) * orb.BobSpeed) * 0.45f));

            if (orb.SpinSpeed > 0f)
                orb.Transform.Rotate(orb.SpinAxis, orb.SpinSpeed * delta, Space.World);
        }
    }

    // The sky as it was before the finale touched it, taken the first
    // time it is changed so the restore hands back the real values even
    // if another mod had its own night running.
    private static void SaveFinaleSky()
    {
        if (finaleSkySaved)
            return;

        finaleSavedAmbientMode = RenderSettings.ambientMode;
        finaleSavedAmbient     = RenderSettings.ambientLight;
        finaleSavedFog         = RenderSettings.fog;
        finaleSavedFogColor    = RenderSettings.fogColor;
        finaleSavedFogMode     = RenderSettings.fogMode;
        finaleSavedFogDensity  = RenderSettings.fogDensity;
        finaleSkySaved         = true;
    }

    // Everything the finale changed, put back: gravity, the map folders,
    // the sky, the dressing and the overlay, and the board's perch if
    // the show had moved it. Safe to call when nothing is up.
    public static void StopFinale()
    {
        finaleEpoch++;
        finaleRunning = false;

        if (finaleGravityEngaged)
        {
            GTPlayer player = GTPlayer.Instance;

            // Unset before anything else: the token must leave the
            // override table while it still exists as a key.
            if (player != null && finaleGravityToken != null)
                player.UnsetGravityOverride(finaleGravityToken);

            if (finaleGravityController != null)
                finaleGravityController.GravityMultiplier = finaleGravitySaved;

            if (finaleGravityToken != null)
                Object.Destroy(finaleGravityToken);

            finaleGravityController = null;
            finaleGravityToken      = null;
            finaleGravityEngaged    = false;

            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: gravity restored");
        }

        for (int i = 0; i < finaleHidden.Count; i++)
        {
            GameObject folder = finaleHidden[i];

            if (folder != null)
                folder.SetActive(finaleHiddenState[i]);
        }

        if (finaleHidden.Count > 0)
            UnityEngine.Debug.Log(
                    $"[RIFTIX] Countdown finale: {finaleHidden.Count} map folders restored");

        finaleHidden.Clear();
        finaleHiddenState.Clear();

        if (finaleSkySaved)
        {
            RenderSettings.ambientMode  = finaleSavedAmbientMode;
            RenderSettings.ambientLight = finaleSavedAmbient;
            RenderSettings.fog          = finaleSavedFog;
            RenderSettings.fogColor     = finaleSavedFogColor;
            RenderSettings.fogMode      = finaleSavedFogMode;
            RenderSettings.fogDensity   = finaleSavedFogDensity;
            finaleSkySaved              = false;

            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: lighting restored");
        }

        if (finaleRoot != null)
            Object.Destroy(finaleRoot);

        finaleRoot = null;
        finaleOrbs.Clear();

        if (finaleOverlay != null)
            Object.Destroy(finaleOverlay);

        finaleOverlay     = null;
        finaleBlackout    = null;
        finaleFlash       = null;
        finaleBarTop      = null;
        finaleBarBottom   = null;
        finaleTitle       = null;
        finaleBarShown    = 0f;
        finaleBarHidden   = 0f;

        countdownRestOverride = null;

        bool wasDressed = finaleDressed;
        finaleDressed   = false;

        if (wasDressed)
            UnityEngine.Debug.Log("[RIFTIX] Countdown finale: world restored");
    }

    // Mjolnir on your left hand, networked to the whole room. The bundle is
    // committed to this repo (bundles/thor_hammer) and Console falls back to
    // RiftixAssetsURL when ServerData does not know it.
    public static void SpawnHammer()
    {
        if (!CanSpawn(out string reason))
        {
            // Same quiet flip-off as the picture: saved switch states replay
            // at startup before a room exists (a real press gets the reason).
            SetSwitchOff("Thor Hammer");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        hammerAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). The anchor lands the
        // hammer on your left hand - BindObject's slot 1 - and the zero grip
        // pose puts its origin in the palm; colliders are stripped here too,
        // because a held collider lets you climb your own hammer.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, HammerBundle, HammerAsset, hammerAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, hammerAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, hammerAssetId, HammerAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, hammerAssetId, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, hammerAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("Thor hammer on.");

        CoroutineManager.Instance.StartCoroutine(ResendHammer());
        CoroutineManager.Instance.StartCoroutine(WatchForRaise(hammerAssetId));
    }

    public static void RemoveHammer()
    {
        DestroyAsset(hammerAssetId);

        hammerAssetId = -1;
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-up commands (Console waits ten seconds for the asset), so
    // re-send the grip once everyone has had twelve seconds to catch up. The
    // anchor goes first: BindObject re-parents, so the zero pose must land
    // after it rather than be re-parented away.
    private static IEnumerator ResendHammer()
    {
        int id = hammerAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id))
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, HammerAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, id, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, id, Quaternion.identity);
    }

    // Only the hammer's owner watches: raise it above your head and the room
    // gets one lightning strike on it through the existing networked "strike"
    // command (the bolt is drawn upward from the position it is given, so it
    // erupts out of the hammer). Dropping the hand back below your head
    // re-arms the trigger, and the loop dies with the hammer or the room.
    private static IEnumerator WatchForRaise(int assetId)
    {
        // The bundle lands asynchronously: Alive is false the instant
        // this coroutine starts (Unity runs it to its first yield on
        // the spot), so the old while evaluated once, failed, and the
        // watcher died before the hammer ever existed - the raise
        // never fired for the whole session. Wait for the asset
        // first, exactly like the cowboy fit does, then watch for as
        // long as it lives.
        float giveUp = Time.time + 12f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        bool armed = false;

        while (Alive(assetId))
        {
            VRRig     localRig = VRRig.LocalRig;
            Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                         ? localRig.head.rigTarget.transform
                                         : null;

            if (head == null)
            {
                yield return null;
                continue;
            }

            Transform hammer = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
            float     handY  = hammer.position.y;
            float     headY  = head.position.y;

            if (handY <= headY)
                armed = true;
            else if (armed && handY > headY + RaiseHeight)
            {
                armed = false;

                // Re-gated like every other networked strike: the
                // switch was checked once at spawn, this fires later.
                if (HamburburData.LocalAdminAccess)
                    GTConsole.ExecuteCommand("strike", ReceiverGroup.All, hammer.position);
            }

            yield return null;
        }
    }

    // ---------------------------------------------------------------------
    // The cowboy set: a worn hat on your head and a Schofield on your right
    // hand, both networked so the whole room sees the outfit. The gun twirls
    // on your finger until the trigger stops it - then it fires: a brass
    // bullet out of the muzzle, and a hit lays the player out on the ground,
    // drops them out of sight for half a minute and puts them back.
    // ---------------------------------------------------------------------

    public static string CowboyDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Cowboy Set");

        return
                $"Cowboy Set: {(button != null && button.enabled
                                        ? "<color=green>ON</color>"
                                        : "<color=red>OFF</color>")}";
    }

    public static void SpawnCowboy()
    {
        if (!CanSpawn(out string reason))
        {
            // Same quiet flip-off as the picture: saved switch states replay
            // at startup before a room exists (a real press gets the reason).
            SetSwitchOff("Cowboy Set");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (cowboyHatAssetId >= 0)
            return;

        cowboyHatAssetId = GTConsole.GetFreeAssetID();
        cowboyGunAssetId = GTConsole.GetFreeAssetID();

        cowboySpinAngle      = 0f;
        cowboySpinResumeAt   = float.NegativeInfinity;
        cowboyTriggerWasDown = false;

        NotifiLib.SendNotification("Cowboy set on.");

        UnityEngine.Debug.Log($"[RIFTIX] Cowboy: spawn requested hat={cowboyHatAssetId} gun={cowboyGunAssetId}");

        // Both pieces live in one bundle, so they are spawned in turn: two
        // asset-spawns at once make Console download the same bytes twice
        // and the second LoadFromMemory is rejected ("another AssetBundle
        // with the same files is already loaded"), which can lose the race
        // to the pool and drop the gun. The gun starts only once the hat
        // has instantiated, so it loads out of the bundle the hat put
        // there instead of racing it.
        CoroutineManager.Instance.StartCoroutine(SpawnCowboyPieces());
        CoroutineManager.Instance.StartCoroutine(ResendCowboy());
        CoroutineManager.Instance.StartCoroutine(FitCowboyHat(cowboyHatAssetId));
    }

    // Hat first, Schofield the moment the hat has come up. Ten seconds is
    // Console's own wait - if the hat never appears the gun still gets its
    // turn instead of hanging behind it.
    private static IEnumerator SpawnCowboyPieces()
    {
        // Capture the generation and BOTH ids: RemoveCowboy (or a room
        // reset) during the ten-second wait used to leave this stale run
        // with the fields reset under it - it then sent asset-spawn for
        // id -1 (an asset nothing can ever destroy, riding your hand
        // until the room dies) or double-spawned the NEW run's gun and
        // lost the bundle load race the comment below warns about.
        int epoch = ++cowboySpawnEpoch;
        int hatId = cowboyHatAssetId;
        int gunId = cowboyGunAssetId;

        SendCowboyAnchor(hatId, CowboyHatAnchor, CowboyHatAsset, Vector3.zero);

        float giveUp = Time.time + 10f;

        while (!Alive(hatId) && Time.time < giveUp)
            yield return null;

        // A newer spawn, a remove or a room change owns these ids now.
        if (epoch != cowboySpawnEpoch)
            yield break;

        // The one line that answers "why can't I see it": if the hat
        // never came up, the log will say so (Console logs the download
        // and load failures on its side of this).
        UnityEngine.Debug.Log($"[RIFTIX] Cowboy: hat {(Alive(hatId) ? "spawned" : "MISSING after 10s")} - starting gun");

        if (gunId < 0)
            yield break;

        SendCowboyAnchor(gunId, CowboyGunAnchor, CowboyGunAsset, Vector3.zero);
    }

    // The full spawn/anchor/pose run for one piece: spawn, colliders out
    // (hands must not climb their own outfit), anchor, then the pose -
    // anchor goes before the pose because BindObject re-parents and would
    // otherwise carry the pose away with it.
    private static void SendCowboyAnchor(int assetId, int anchorSlot, string assetName,
            Vector3 localPosition)
    {
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, CowboyBundle, assetName, assetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, assetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, assetId, anchorSlot,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, assetId, localPosition);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, assetId,
                Quaternion.identity);
    }

    // The hat rides the crown, fitted from the head mesh's own bounds so it
    // always lands above the eyes instead of over them (the source prefab's
    // off-origin parking is what used to drop it across your face). Waits for
    // the bundle to land, measures the head and the hat, then sets the fit.
    private static IEnumerator FitCowboyHat(int assetId)
    {
        float giveUp = Time.time + 12f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId))
        {
            UnityEngine.Debug.Log("[RIFTIX] Cowboy: hat never appeared - no fit");

            yield break;
        }

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Cowboy: no local head mesh - no fit");

            yield break;
        }

        Transform headMesh = localRig.headMesh.transform;

        Renderer headRenderer = localRig.headMesh.GetComponentInChildren<Renderer>();
        float    headTop      = headRenderer != null
                                        ? headRenderer.bounds.max.y
                                        : headMesh.position.y + 0.12f;

        Renderer hatRenderer = GTConsole.ConsoleAssets[assetId].AssetObject
                                       .GetComponentInChildren<Renderer>();
        float hatHalf = hatRenderer != null ? hatRenderer.bounds.size.y * 0.5f : 0.09f;

        // Centre of the hat a little under the top of the head's bounds, so
        // the crown sinks in a touch and the brim clears the brow.
        Vector3 world = new(headMesh.position.x, headTop + (hatHalf * 0.75f), headMesh.position.z);
        Vector3 local = headMesh.InverseTransformPoint(world);

        UnityEngine.Debug.Log($"[RIFTIX] Cowboy: hat fitted headTop={headTop:F3} " +
                              $"hatHalf={hatHalf:F3} local={local}");

        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, assetId, local);
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-up commands (Console waits ten seconds for the asset), so
    // re-send both pieces once everyone has had twelve seconds to catch up -
    // the hat gets re-fitted because the re-anchor runs after its fit.
    private static IEnumerator ResendCowboy()
    {
        int hatId = cowboyHatAssetId;
        int gunId = cowboyGunAssetId;

        yield return new WaitForSeconds(12f);

        if (Alive(hatId))
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, hatId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, hatId, CowboyHatAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
            CoroutineManager.Instance.StartCoroutine(FitCowboyHat(hatId));
        }

        if (Alive(gunId))
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, gunId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, gunId, CowboyGunAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
            GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, gunId,
                    Vector3.zero);
            GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, gunId,
                    Quaternion.identity);
        }
    }

    public static void RemoveCowboy()
    {
        // Cancels a piece-spawn still waiting on its download, so the
        // stale run cannot spawn an id -1 gun after this cleanup.
        cowboySpawnEpoch++;

        // Destroy whenever a spawn was REQUESTED, not only when it is
        // already alive: a still-downloading asset is not in the table
        // yet, and skipping it there orphaned the piece - it landed
        // later with nobody holding its id. Console's destroy handler
        // waits up to ten seconds for the id to appear, so this lands
        // as soon as the download finishes.
        if (cowboyHatAssetId >= 0)
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, cowboyHatAssetId);

        if (cowboyGunAssetId >= 0)
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, cowboyGunAssetId);

        cowboyHatAssetId = -1;
        cowboyGunAssetId = -1;

        DropCowboyFX();
        RestoreCowboyKills();
    }

    // The bullet, the flash and the trigger state go with the set.
    private static void DropCowboyFX()
    {
        if (cowboyBullet != null)
            Object.Destroy(cowboyBullet);

        if (cowboyFlash != null)
            Object.Destroy(cowboyFlash);

        cowboyBullet         = null;
        cowboyFlash          = null;
        cowboyBulletLife     = 0f;
        cowboySpinResumeAt   = float.NegativeInfinity;
        cowboyTriggerWasDown = false;
    }

    // One line from Console's Update: the flourish twirls the Schofield on
    // the finger, the trigger edge stops it and fires, the bullet flies and
    // the muzzle flash burns down.
    public static void CowboyTick()
    {
        bool gunAlive = Alive(cowboyGunAssetId);

        if (cowboyFlash != null && Time.time >= cowboyFlashUntil)
        {
            Object.Destroy(cowboyFlash);
            cowboyFlash = null;
        }

        if (gunAlive && Time.time >= cowboySpinResumeAt)
        {
            // The flourish: the gun rolls about the axis through the finger.
            // The wrapper points the barrel down +Z, so the roll is around
            // local X - the barrel sweeps the vertical like a real twirl.
            cowboySpinAngle = (cowboySpinAngle + (CowboySpinSpeed * Time.deltaTime)) % 360f;

            GTConsole.ConsoleAssets[cowboyGunAssetId].AssetObject.transform.localRotation =
                    Quaternion.AngleAxis(cowboySpinAngle, Vector3.right);
        }

        if (cowboyBullet != null)
        {
            Vector3 from = cowboyBullet.transform.position;
            Vector3 step = cowboyBulletVelocity * Time.deltaTime;

            RaycastHit hit = default;

            bool struck = step.sqrMagnitude > 0f &&
                          Physics.Raycast(from, step.normalized, out hit,
                                  step.magnitude, ConsoleUtils.NoInvisLayerMask());

            if (struck || cowboyBulletLife <= 0f)
            {
                if (struck)
                {
                    VRRig victim = hit.collider != null
                                           ? hit.collider.GetComponentInParent<VRRig>()
                                           : null;

                    // The kill is local theatre: this client lays the rig
                    // out and hides it, the room (and the player) see no
                    // change at all - the same deal as the Ripper's hides.
                    if (victim != null && !victim.isLocal)
                    {
                        CoroutineManager.Instance.StartCoroutine(CowboyKill(victim));
                        NotifiLib.SendNotification("Hit - they are down.");
                    }
                    else
                    {
                        CowboySpark(hit.point);
                    }
                }

                Object.Destroy(cowboyBullet);
                cowboyBullet = null;
            }
            else
            {
                cowboyBullet.transform.position = from + step;
                cowboyBulletLife -= Time.deltaTime;
            }
        }

        bool trigger;

        try
        {
            trigger = ControllerInputPoller.TriggerFloat(XRNode.RightHand) > 0.5f;
        }
        catch
        {
            return;
        }

        bool fresh = trigger && !cowboyTriggerWasDown;
        cowboyTriggerWasDown = trigger;

        if (fresh && gunAlive)
            CowboyFire();
    }

    // The shot: the flourish holds (the gun snaps level first, so the
    // bullet leaves down the barrel's own forward), the bullet starts at
    // the muzzle and the right hand feels the kick.
    private static void CowboyFire()
    {
        if (!Alive(cowboyGunAssetId))
            return;

        // Level now, twirl back in a moment: the spin angle resets with the
        // pose, so the flourish picks up exactly where level leaves off.
        cowboySpinAngle    = 0f;
        cowboySpinResumeAt = Time.time + 0.9f;

        Transform gun = GTConsole.ConsoleAssets[cowboyGunAssetId].AssetObject.transform;
        gun.localRotation = Quaternion.identity;

        Vector3 muzzle = gun.TransformPoint(0f, 0f, CowboyMuzzleForward);
        Vector3 dir    = gun.TransformDirection(Vector3.forward);

        SpawnCowboyFlash(muzzle, 6f, 9f, 0.07f, new Color(1f, 0.85f, 0.55f));
        SpawnCowboyBullet(muzzle, dir);

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger != null)
            tagger.StartVibration(false, 0.7f, 0.12f);
    }

    // The bullet: a stretched capsule - brass body the wrapper's own
    // material family - with no collider, because the raycast does the
    // hitting. Straight and a little heavy over its short life.
    private static void SpawnCowboyBullet(Vector3 position, Vector3 direction)
    {
        if (cowboyBullet != null)
            Object.Destroy(cowboyBullet);

        GameObject bullet = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        Object.Destroy(bullet.GetComponent<Collider>());

        bullet.name = "RIFTIX_CowboyBullet";
        bullet.transform.position = position;
        bullet.transform.rotation = Quaternion.LookRotation(direction) *
                                    Quaternion.Euler(90f, 0f, 0f);
        bullet.transform.localScale = new(0.02f, 0.05f, 0.02f);

        Material material = FinaleOpaqueMaterial(new Color(0.85f, 0.66f, 0.28f));

        if (material != null)
            SetFxMaterial(bullet.GetComponent<Renderer>(), material);

        cowboyBullet         = bullet;
        cowboyBulletVelocity = direction * CowboyBulletSpeed;
        cowboyBulletLife     = 1.5f;
    }

    // One hot point light where the muzzle was (or where the bullet met
    // the world), burning down over a couple of frames.
    private static void SpawnCowboyFlash(Vector3 position, float range, float intensity,
            float duration, Color color)
    {
        if (cowboyFlash != null)
            Object.Destroy(cowboyFlash);

        GameObject flash = new("RIFTIX_CowboyFlash");
        flash.transform.position = position;

        Light light = flash.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = color;
        light.range     = range;
        light.intensity = intensity;
        light.shadows   = LightShadows.None;

        cowboyFlash      = flash;
        cowboyFlashUntil = Time.time + duration;
    }

    private static void CowboySpark(Vector3 point) =>
            SpawnCowboyFlash(point, 2.5f, 5f, 0.05f, new Color(1f, 0.9f, 0.7f));

    // A hit, staged on this client only: the rig is laid out where it
    // stood (the pose is forced every pass - the network drives the rig
    // every frame, exactly how the Ripper's hides re-assert), then hidden
    // for half a minute, then put back as it was. Nothing goes over the
    // network; the room and the player see no change at all.
    private static IEnumerator CowboyKill(VRRig victim)
    {
        if (victim == null || victim.isLocal || cowboyKills.Contains(victim))
            yield break;

        int epoch = cowboyKillEpoch;
        cowboyKills.Add(victim);

        Renderer[] renderers = victim.GetComponentsInChildren<Renderer>(true);

        Transform anchor = victim.headMesh != null ? victim.headMesh.transform : victim.transform;
        Vector3   feet   = victim.transform.position;

        float groundY = feet.y;

        if (Physics.Raycast(anchor.position + Vector3.up * 0.5f, Vector3.down, out RaycastHit ground,
                40f, ConsoleUtils.NoInvisLayerMask()))
            groundY = ground.point.y;

        // Face-down flat: tipped over on X, keeping the yaw they were
        // facing, resting a little above the floor so limbs do not clip.
        Quaternion lay = Quaternion.Euler(90f, victim.transform.eulerAngles.y, 0f);
        Vector3   rest = new(feet.x, groundY + 0.25f, feet.z);

        float until = Time.time + 2.5f;

        while (Time.time < until && victim != null && epoch == cowboyKillEpoch)
        {
            victim.transform.position = rest;
            victim.transform.rotation = lay;
            yield return null;
        }

        // Out of sight: GT re-enables the renderers on its own sync, so the
        // hide is re-asserted every pass while it lasts.
        foreach (Renderer renderer in renderers)
            if (renderer != null)
                renderer.enabled = false;

        until = Time.time + 30f;

        while (Time.time < until && victim != null && epoch == cowboyKillEpoch)
        {
            foreach (Renderer renderer in renderers)
                if (renderer != null && renderer.enabled)
                    renderer.enabled = false;

            yield return null;
        }

        // Back to normal: the sync kept the rig true underneath the hide,
        // so letting go shows them exactly where they really are.
        foreach (Renderer renderer in renderers)
            if (renderer != null)
                renderer.enabled = true;

        cowboyKills.Remove(victim);
    }

    // The set comes off mid-kill: stand everyone back up right now. The
    // epoch ends the running sequence before its own restore does, so the
    // hide cannot re-apply after this.
    private static void RestoreCowboyKills()
    {
        cowboyKillEpoch++;

        foreach (VRRig victim in cowboyKills)
        {
            if (victim == null)
                continue;

            foreach (Renderer renderer in victim.GetComponentsInChildren<Renderer>(true))
                renderer.enabled = true;
        }

        cowboyKills.Clear();
    }

    // ---------------------------------------------------------------------
    // Travis: the travisscott figure from Console's ServerData (the bundle
    // is 5.46 MB, hosted by Seralyth and by OMMALLEYGT's fork, so the
    // download lands on the first or second try - no copy in this repo).
    // Spawned as a statue in front of you: colliders stripped, networked
    // like every other asset here, position re-sent for slow downloaders.
    // ---------------------------------------------------------------------

    private const string TravisBundle = "travis";
    private const string TravisAsset  = "travisscott";

    // The prefab is built at statue size; this is the scale the other
    // menus spawn it at, which lands it around life size.
    private static readonly Vector3 TravisScale = Vector3.one * 0.38f;

    private static int travisAssetId = -1;

    public static string TravisDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Travis");

        return
                $"Travis: {(button != null && button.enabled
                                     ? "<color=green>ON</color>"
                                     : "<color=red>OFF</color>")}";
    }

    public static void SpawnTravis()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Travis");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("Travis");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres ahead of you, turned to face you...
        Vector3 position = head.position + forward * SpawnDistance;

        // ...and standing on whatever is under that spot: the figure has no
        // fixed spot on the map, so a downward ray picks the floor instead
        // of guessing a height and leaving it floating or buried.
        if (Physics.Raycast(head.position + (forward * SpawnDistance), Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        travisAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, TravisBundle, TravisAsset, travisAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, travisAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, travisAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, travisAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, travisAssetId, TravisScale);

        NotifiLib.SendNotification("Travis spawned.");

        CoroutineManager.Instance.StartCoroutine(ResendTravis());
    }

    public static void RemoveTravis()
    {
        DestroyAsset(travisAssetId);

        travisAssetId = -1;
    }

    // 5.46 MB is the slowest bundle here: anyone still pulling it when the
    // spawn went out would drop the placement commands (Console waits ten
    // seconds per asset), so re-send them at twelve seconds.
    private static IEnumerator ResendTravis()
    {
        int id = travisAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || travisAssetId != id || !Alive(id))
            yield break;

        Transform statue = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, statue.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, statue.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, TravisScale);
    }

    // ---------------------------------------------------------------------
    // OMALLEY: the memorial for the user's cat. A grave marker with his
    // name and the user's own words baked on the plaque, a grey cat
    // sitting beside it looking at you, a candle, and a sad piano loop
    // written from scratch (the song he asked for is copyrighted, so an
    // original tune stands in). Placement is the Travis statue's: three
    // metres ahead, feet on the floor, turned to face you.
    // ---------------------------------------------------------------------

    private const string MemorialBundle = "riftix_memorial";
    private const string MemorialAsset  = "MemorialRiftix";
    private const string MemorialSound  = "Song";

    private static int memorialAssetId = -1;

    public static string MemorialDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("OMALLEY");

        return
                $"OMALLEY: {(button != null && button.enabled
                                     ? "<color=green>ON</color>"
                                     : "<color=red>OFF</color>")}";
    }

    public static void SpawnMemorial()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("OMALLEY");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("OMALLEY");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres ahead, standing on whatever is under that spot.
        Vector3 position = head.position + forward * SpawnDistance;

        if (Physics.Raycast(head.position + (forward * SpawnDistance), Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        memorialAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). The sound rides the
        // spawn: baked AudioSource plays on awake on every client, with
        // asset-playsound as the backstop (Console skips a source that is
        // already playing, so it never restarts the loop).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, MemorialBundle, MemorialAsset, memorialAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, memorialAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, memorialAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, memorialAssetId, rotation);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, memorialAssetId, MemorialSound, null);

        NotifiLib.SendNotification("For OMALLEY.");

        CoroutineManager.Instance.StartCoroutine(ResendMemorial());
        CoroutineManager.Instance.StartCoroutine(LocalMemorialSong(memorialAssetId));
    }

    public static void RemoveMemorial()
    {
        DestroyAsset(memorialAssetId);

        memorialAssetId = -1;
    }

    // Re-send the placement at twelve seconds for anyone still pulling
    // the bundle. The sound is left out: the loop never stops, so a
    // replay would restart the tune from the top.
    private static IEnumerator ResendMemorial()
    {
        int id = memorialAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || memorialAssetId != id || !Alive(id))
            yield break;

        Transform marker = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, marker.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, marker.rotation);
    }

    // ---------------------------------------------------------------------
    // The real song, played from his own disk over the grave - this
    // client only. The bundle itself keeps the original piano loop for
    // everyone else: every bundle in this menu is fetched from
    // raw.githubusercontent, so baking the track in would mean uploading
    // a copyrighted song to a public repo. The file never leaves the
    // machine; the DLL only knows where to look for it.
    // ---------------------------------------------------------------------

    // First path that exists wins. The plugins copy is a backup of the
    // Downloads file (made when this was set up) so clearing Downloads
    // does not silence the grave.
    private static string MemorialSongFile()
    {
        string downloads = Path.Combine(
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
                "Downloads");

        string[] candidates =
        {
                Path.Combine(downloads, "back to friends - sombr - SoundLoadMate.com.mp3"),
                Path.Combine(downloads, "omalley song.mp3"),

                // Next to the menu DLL: Application.dataPath is
                // <game>/Gorilla Tag_Data, so the game root is two up.
                Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..",
                        "BepInEx", "plugins", "riftix_omalley.mp3")),
        };

        foreach (string candidate in candidates)
            if (File.Exists(candidate))
                return candidate;

        return null;
    }

    // Waits for the grave to exist, then swaps the clip on its own
    // AudioSource: same position, rolloff and loop, only the tune
    // changes. Nothing here crosses the network.
    private static IEnumerator LocalMemorialSong(int id)
    {
        string path = MemorialSongFile();

        if (path == null)
            yield break;

        // The asset arrives over the network first (Console waits up to
        // ten seconds for it).
        float until = Time.time + 20f;

        while (Time.time < until && (id < 0 || memorialAssetId != id || !Alive(id)))
            yield return null;

        if (id < 0 || memorialAssetId != id || !Alive(id))
            yield break;

        Transform song = GTConsole.ConsoleAssets[id].AssetObject.transform.Find("Song");

        if (song == null || !song.TryGetComponent(out AudioSource source))
            yield break;

        using (UnityWebRequest request =
                       UnityWebRequestMultimedia.GetAudioClip(new System.Uri(path).AbsoluteUri, AudioType.MPEG))
        {
            request.timeout = 30;

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                UnityEngine.Debug.Log($"[RIFTIX] OMMALLEY: local song failed ({path}): {request.error}");

                yield break;
            }

            AudioClip clip = DownloadHandlerAudioClip.GetContent(request);

            if (clip != null && clip.loadState != AudioDataLoadState.Loaded &&
                clip.loadState != AudioDataLoadState.Failed)
            {
                clip.LoadAudioData();

                float loadUntil = Time.time + 10f;

                while (clip.loadState == AudioDataLoadState.Loading && Time.time < loadUntil)
                    yield return null;
            }

            // The grave must still be ours after the decode.
            if (clip == null || clip.loadState != AudioDataLoadState.Loaded ||
                id < 0 || memorialAssetId != id || !Alive(id))
                yield break;

            source.Stop();
            source.clip = clip;
            source.loop = true;
            source.Play();

            UnityEngine.Debug.Log($"[RIFTIX] OMMALLEY: local song playing ({clip.length:F1}s)");
        }
    }

    // ---------------------------------------------------------------------
    // 3 bros: the cartoon cat, Slender Man and Siren Head standing
    // side by side the way the user's video poses them at 0:15 - feet
    // on the floor, facing the player, cat to the left. One asset
    // spawns the whole trio (single wrapper root in the bundle), so
    // one spawn command brings all three for the room.
    // ---------------------------------------------------------------------

    private const string ThreeBrosBundle = "three_bros";
    private const string ThreeBrosAsset  = "ThreeBrosRiftix";
    private const string ThreeBrosSound  = "Purr";

    private static int threeBrosAssetId = -1;

    public static string ThreeBrosDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("3 bros");

        return
                $"3 bros: {(button != null && button.enabled
                                   ? "<color=green>ON</color>"
                                   : "<color=red>OFF</color>")}";
    }

    public static void SpawnThreeBros()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("3 bros");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("3 bros");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres ahead, standing on whatever is under that spot.
        Vector3 position = head.position + forward * SpawnDistance;

        if (Physics.Raycast(head.position + (forward * SpawnDistance), Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        threeBrosAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds). The purr
        // rides the spawn: baked AudioSource plays on awake on every
        // client, with asset-playsound as the backstop (Console skips
        // a source that is already playing, so it never restarts).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ThreeBrosBundle, ThreeBrosAsset, threeBrosAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, threeBrosAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, threeBrosAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, threeBrosAssetId, rotation);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, threeBrosAssetId, ThreeBrosSound, null);

        NotifiLib.SendNotification("3 bros.");

        CoroutineManager.Instance.StartCoroutine(ResendThreeBros());
    }

    public static void RemoveThreeBros()
    {
        DestroyAsset(threeBrosAssetId);

        threeBrosAssetId = -1;
    }

    // Re-send the placement at twelve seconds for anyone still pulling
    // the bundle (its meshes are the biggest here). The sound is left
    // out: the purr never stops, so a replay would restart it.
    private static IEnumerator ResendThreeBros()
    {
        int id = threeBrosAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || threeBrosAssetId != id || !Alive(id))
            yield break;

        Transform trio = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, trio.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, trio.rotation);
    }

    // ---------------------------------------------------------------------
    // Mahoraga: the JJK Eight-Handled Sword Divergent Sila. It rises out
    // of the ground behind you when it spawns, turned to face you. From
    // then on only the wheel moves: punch the body and the dharma wheel
    // on its head spins up and the baked strike rings - the hit goes out
    // as "mahoraga-hit" so every client spins and rings together (see
    // Console.MahoragaAnimate).
    // ---------------------------------------------------------------------

    private const string MahoragaBundle = "mahoraga";
    private const string MahoragaAsset  = "MahoragaRiftix";

    private static int mahoragaAssetId = -1;

    public static string MahoragaDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Mahoraga");

        return
                $"Mahoraga: {(button != null && button.enabled
                                   ? "<color=green>ON</color>"
                                   : "<color=red>OFF</color>")}";
    }

    public static void SpawnMahoraga()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Mahoraga");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("Mahoraga");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres BEHIND you, standing on whatever is under that spot.
        Vector3 behind = head.position - forward * SpawnDistance;

        Vector3 position = behind;

        if (Physics.Raycast(behind, Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        // Turn it to face you - spin around and it is looking right at
        // you the way the reference poses it.
        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        mahoragaAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds). No sound
        // rides the spawn - the strike only plays when a hand lands.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, MahoragaBundle, MahoragaAsset, mahoragaAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, mahoragaAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, mahoragaAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, mahoragaAssetId, rotation);

        NotifiLib.SendNotification("Mahoraga.");

        CoroutineManager.Instance.StartCoroutine(ResendMahoraga());
    }

    public static void RemoveMahoraga()
    {
        DestroyAsset(mahoragaAssetId);

        mahoragaAssetId = -1;
    }

    // Re-send the placement at twelve seconds for anyone still pulling
    // the bundle (1.5 MB of mesh plus the 4K atlas). The strike is left
    // out: it is a hit reaction, not ambience.
    private static IEnumerator ResendMahoraga()
    {
        int id = mahoragaAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || mahoragaAssetId != id || !Alive(id))
            yield break;

        Transform body = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, body.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, body.rotation);
    }

    // ---------------------------------------------------------------------
    // Tornado: the stylized fire column from this repo's bundles/tornado
    // (see BuildTornadoBundle2022.cs). It plants itself three metres
    // behind you, spins its whole body and then slow-roams the map on its
    // own, raycast onto the ground as it goes so it never floats or
    // sinks. Only the client that spawned it walks it and only that
    // client's own player gets pulled in - everyone else smooth-follows
    // the "tornado-sync" snapshots (see Console.TornadoAnimate).
    // ---------------------------------------------------------------------

    private const string TornadoBundle = "tornado";
    private const string TornadoAsset  = "TornadoRiftix";

    private static int tornadoAssetId = -1;

    // Ids this client spawned itself. Console.TornadoAnimate asks for
    // this before it simulates anything, so a column somebody else
    // dropped in the room is only ever watched - never walked, and never
    // allowed to drag the local player across the map.
    private static readonly HashSet<int> tornadoOwned = [];

    public static bool OwnsTornado(int assetId) => tornadoOwned.Contains(assetId);

    public static string TornadoDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Tornado");

        return
                $"Tornado: {(button != null && button.enabled
                                  ? "<color=green>ON</color>"
                                  : "<color=red>OFF</color>")}";
    }

    public static void SpawnTornado()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Tornado");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("Tornado");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres behind you with its foot on whatever is under that
        // spot - the bundle's pivot is already at the base of the column.
        Vector3 behind   = head.position - forward * SpawnDistance;
        Vector3 position = behind;

        if (Physics.Raycast(behind, Vector3.down, out RaycastHit hit, 20f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 2f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        tornadoAssetId = GTConsole.GetFreeAssetID();
        tornadoOwned.Add(tornadoAssetId);

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, TornadoBundle, TornadoAsset, tornadoAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, tornadoAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, tornadoAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, tornadoAssetId, rotation);

        NotifiLib.SendNotification("Tornado.");

        CoroutineManager.Instance.StartCoroutine(ResendTornado());
    }

    public static void RemoveTornado()
    {
        DestroyAsset(tornadoAssetId);

        tornadoOwned.Remove(tornadoAssetId);
        tornadoAssetId = -1;
    }

    // Re-send the placement at eight seconds for anyone still pulling the
    // bundle. The roam is left out: it starts from wherever the column
    // actually is on each client.
    private static IEnumerator ResendTornado()
    {
        int id = tornadoAssetId;

        yield return new WaitForSeconds(8f);

        if (id < 0 || tornadoAssetId != id || !Alive(id))
            yield break;

        Transform body = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, body.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, body.rotation);
    }

    // ---------------------------------------------------------------------
    // Wendigo: bundles/wendigo - a wendigo plants itself three metres
    // in front of you, faces you and cycles idle -> walk -> run ->
    // chase on its own. The whole cycle is baked into the bundle's
    // AnimatorController (no parameters: each state hands over to the
    // next when its clip runs out), so there is nothing to sync - every
    // client that receives the spawn just watches the same loop.
    // ---------------------------------------------------------------------

    private const string WendigoBundle = "wendigo";
    private const string WendigoAsset  = "Wendigo";

    private static int wendigoAssetId = -1;

    public static string WendigoDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Wendigo");

        // The stalker wears its hit points while the shotgun can still
        // spend them - three shots and the switch reads OFF.
        string hp = Alive(wendigoAssetId) && demonHp.TryGetValue(wendigoAssetId, out int points)
                            ? $" <color=yellow>{points}/{SsgMaxHp} HP</color>"
                            : "";

        return
                $"Wendigo: {(button != null && button.enabled
                                  ? "<color=green>ON</color>"
                                  : "<color=red>OFF</color>")}{hp}";
    }

    public static void SpawnWendigo()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Wendigo");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("Wendigo");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres in front of you so it stalks toward your face,
        // standing on whatever is under that spot.
        Vector3 ahead    = head.position + forward * SpawnDistance;
        Vector3 position = ahead;

        if (Physics.Raycast(ahead, Vector3.down, out RaycastHit hit, 20f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 2f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        wendigoAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, WendigoBundle, WendigoAsset, wendigoAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, wendigoAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, wendigoAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, wendigoAssetId, rotation);

        // Three hit points for the shotgun to spend.
        StampDemon(wendigoAssetId, 1f);

        NotifiLib.SendNotification("Wendigo.");
    }

    public static void RemoveWendigo()
    {
        DestroyAsset(wendigoAssetId);

        demonHp.Remove(wendigoAssetId);
        demonBaseScale.Remove(wendigoAssetId);
        wendigoAssetId = -1;
    }

    // ---------------------------------------------------------------------
    // Doom Slayer: bundles/doomslayer - the Doom Slayer rig at human size
    // (1.9 m), planted three metres in front of you. His idle / walk /
    // run cycle is baked into the bundle's AnimatorController (no
    // parameters: each state hands over to the next when its clip runs
    // out), so there is nothing to sync - every client that receives the
    // spawn just watches the same loop. The rig is 96 units tall in the
    // FBX and is built down to 1.9 metres, so the prefab root carries a
    // 0.0198 scale that the death animation's asset-setscale steps
    // start from.
    // ---------------------------------------------------------------------

    private const string DoomSlayerBundle = "doomslayer";
    private const string DoomSlayerAsset  = "DoomSlayer";
    private const float  DoomSlayerScale  = 0.0198f;

    private static int doomSlayerAssetId = -1;

    public static string DoomSlayerDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Doom Slayer");

        string hp = Alive(doomSlayerAssetId) && demonHp.TryGetValue(doomSlayerAssetId, out int points)
                            ? $" <color=yellow>{points}/{SsgMaxHp} HP</color>"
                            : "";

        return
                $"Doom Slayer: {(button != null && button.enabled
                                  ? "<color=green>ON</color>"
                                  : "<color=red>OFF</color>")}{hp}";
    }

    public static void SpawnDoomSlayer()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Doom Slayer");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("Doom Slayer");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Three metres in front of you so he marches toward your face,
        // standing on whatever is under that spot.
        Vector3 ahead    = head.position + forward * SpawnDistance;
        Vector3 position = ahead;

        if (Physics.Raycast(ahead, Vector3.down, out RaycastHit hit, 20f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 2f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        doomSlayerAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, DoomSlayerBundle, DoomSlayerAsset, doomSlayerAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, doomSlayerAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, doomSlayerAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, doomSlayerAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, doomSlayerAssetId, Vector3.one * DoomSlayerScale);

        // Three hit points for the shotgun to spend.
        StampDemon(doomSlayerAssetId, DoomSlayerScale);

        NotifiLib.SendNotification("Doom Slayer.");
    }

    public static void RemoveDoomSlayer()
    {
        DestroyAsset(doomSlayerAssetId);

        demonHp.Remove(doomSlayerAssetId);
        demonBaseScale.Remove(doomSlayerAssetId);
        doomSlayerAssetId = -1;
    }

    // ---------------------------------------------------------------------
    // Skinwalker: bundles/skinwalker - the rigged Smiley spawns nine
    // metres BEHIND you and stalks. It freezes dead the instant you look
    // at it and creeps the moment you look away, whispering TTS lines
    // from its baked Voice source. When it reaches you unseen it snaps
    // to your back and becomes you: your head turns, its head turns;
    // your hands rise, its arms reach for where your hands are - the
    // legs keep walking the bundle's cycle the whole time. The bundle
    // owns the motion (idle -> stalk -> creep baked into its
    // AnimatorController); this coroutine owns where it stands, when it
    // freezes and what it says.
    // ---------------------------------------------------------------------

    private const string SkinwalkerBundle = "skinwalker";
    private const string SkinwalkerAsset  = "Skinwalker";
    private const float  SkinwalkerScale  = 0.05281f;   // baked by the builder: 35.975 units -> 1.9 m
    private const float  SkinwalkerYaw    = 0f;         // + offset if the face does not point down +Z
    private const float  SkinwalkerSpawnDistance = 9f;
    private const string SkinwalkerVoice  = "Voice";

    private static readonly string[] SkinwalkerLines =
    {
        "sw_turnaround", "sw_dontlook", "sw_seeme", "sw_almost", "sw_iamyou",
    };

    private static int  skinwalkerAssetId = -1;
    private static int  skinwalkerEpoch;
    private static bool skinwalkerMimic;

    public static string SkinwalkerDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Skinwalker");

        string hp = Alive(skinwalkerAssetId) && demonHp.TryGetValue(skinwalkerAssetId, out int points)
                            ? $" <color=yellow>{points}/{SsgMaxHp} HP</color>"
                            : "";

        string phase = skinwalkerAssetId == -1 ? ""
                     : skinwalkerMimic ? " <color=orange>MIMIC</color>"
                     : " <color=red>STALKING</color>";

        return
                $"Skinwalker: {(button != null && button.enabled
                                  ? "<color=green>ON</color>"
                                  : "<color=red>OFF</color>")}{phase}{hp}";
    }

    public static void SpawnSkinwalker()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Skinwalker");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("Skinwalker");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Nine metres BEHIND you: you will hear it long before you
        // ever see it.
        Vector3 behind   = head.position - forward * SkinwalkerSpawnDistance;
        Vector3 position = behind;

        if (Physics.Raycast(behind, Vector3.down, out RaycastHit hit, 20f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 2f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer) * Quaternion.Euler(0f, SkinwalkerYaw, 0f);

        skinwalkerAssetId = GTConsole.GetFreeAssetID();
        skinwalkerMimic   = false;

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, SkinwalkerBundle, SkinwalkerAsset, skinwalkerAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, skinwalkerAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, skinwalkerAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, skinwalkerAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, skinwalkerAssetId, Vector3.one * SkinwalkerScale);

        // Three hit points for the shotgun to spend.
        StampDemon(skinwalkerAssetId, SkinwalkerScale);

        CoroutineManager.Instance.StartCoroutine(SkinwalkerRoutine(++skinwalkerEpoch, skinwalkerAssetId));

        NotifiLib.SendNotification("Something spawned behind you.");
    }

    public static void RemoveSkinwalker()
    {
        skinwalkerEpoch++;          // the stalker coroutine checks this
        skinwalkerMimic = false;

        DestroyAsset(skinwalkerAssetId);

        demonHp.Remove(skinwalkerAssetId);
        demonBaseScale.Remove(skinwalkerAssetId);
        skinwalkerAssetId = -1;
    }

    // The stalk: freeze when seen, creep when unseen, whisper in the
    // gaps, and at arm's reach from behind - become the player. Runs on
    // the owner; positions ride asset-setposition to Everyone else on a
    // quarter-second cadence (the same pattern the rising picture uses).
    private static IEnumerator SkinwalkerRoutine(int epoch, int id)
    {
        float nextVoice = Time.time + Random.Range(5f, 9f);
        float nextSync  = 0f;
        bool  frozen    = false;
        bool  mimic     = false;

        Animator animator = null;

        // Filled the moment it snaps to your back.
        Transform headBone = null;
        Transform armRootL = null, armMidL = null, armEndL = null;
        Transform armRootR = null, armMidR = null, armEndR = null;
        Quaternion root0        = Quaternion.identity;
        Quaternion headRel0     = Quaternion.identity;
        Quaternion headPlayRel0 = Quaternion.identity;
        Quaternion armRoot0L = Quaternion.identity, armMid0L = Quaternion.identity;
        Quaternion armRoot0R = Quaternion.identity, armMid0R = Quaternion.identity;
        Vector3 armDir0L = Vector3.zero, armPlane0L = Vector3.zero;
        Vector3 armDir0R = Vector3.zero, armPlane0R = Vector3.zero;
        float armL1L = 0.1f, armL2L = 0.1f, armL1R = 0.1f, armL2R = 0.1f;

        while (epoch == skinwalkerEpoch && id == skinwalkerAssetId)
        {
            // The mimic has to land after the Animator has run this
            // frame - it owns the legs, we overwrite the arms and head
            // on top. The stalk only needs the regular Update beat.
            if (mimic)
                yield return new WaitForEndOfFrame();
            else
                yield return null;

            if (!Alive(id))
                yield break;   // killed or despawned; the kill path flips the switch

            Transform asset    = GTConsole.ConsoleAssets[id].AssetObject.transform;
            VRRig     localRig = VRRig.LocalRig;
            Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

            if (head == null)
                continue;

            if (animator == null)
                animator = asset.GetComponentInChildren<Animator>(true);

            Vector3 headPos = head.position;
            Vector3 pFwd    = head.forward;
            pFwd.y = 0f;

            if (pFwd.sqrMagnitude < 0.0001f)
                pFwd = Vector3.forward;

            pFwd.Normalize();

            Vector3 toPlayer = headPos - asset.position;
            toPlayer.y = 0f;
            float dist = toPlayer.magnitude;

            if (!mimic)
            {
                // ------------------------- STALK -------------------------
                Vector3 dirToAsset = dist > 0.0001f ? -toPlayer / dist : pFwd;
                bool seen = Vector3.Dot(pFwd, dirToAsset) > 0.62f && dist < 14f;

                if (seen)
                {
                    if (!frozen)
                    {
                        frozen = true;
                        if (animator != null)
                            animator.speed = 0f;   // it stops dead the moment you look
                    }
                }
                else
                {
                    if (frozen)
                    {
                        frozen = false;
                        if (animator != null)
                            animator.speed = 1f;
                    }

                    // Creep in - slower as it closes.
                    float speed = dist > 6f ? 1.15f : 0.7f;

                    if (dist > 0.01f)
                    {
                        Vector3 next = asset.position + (toPlayer / dist) * speed * Time.deltaTime;

                        if (Physics.Raycast(new Vector3(next.x, headPos.y + 1f, next.z),
                                            Vector3.down, out RaycastHit ground, 6f))
                            next.y = ground.point.y;

                        asset.position = next;
                    }

                    Quaternion want = Quaternion.LookRotation(dist > 0.0001f ? toPlayer / dist : pFwd)
                                      * Quaternion.Euler(0f, SkinwalkerYaw, 0f);
                    asset.rotation = Quaternion.Slerp(asset.rotation, want, 9f * Time.deltaTime);
                }

                // Behind you and unseen at arm's reach: snap to your
                // back and start wearing your rig.
                if (!seen && dist < 2.2f)
                {
                    mimic = true;
                    skinwalkerMimic = true;
                    frozen = false;

                    if (animator != null)
                        animator.speed = 1f;

                    root0 = asset.rotation;

                    headBone = asset.Find("Armature/Bone");
                    armRootL = asset.Find("Armature/Bone.002");
                    armMidL  = asset.Find("Armature/Bone.003");
                    armEndL  = asset.Find("Armature/Bone.004");
                    armRootR = asset.Find("Armature/Bone.005");
                    armMidR  = asset.Find("Armature/Bone.006");
                    armEndR  = asset.Find("Armature/Bone.007");

                    if (headBone != null && armRootL != null && armRootR != null &&
                        armMidL != null && armEndL != null && armMidR != null && armEndR != null)
                    {
                        headRel0     = Quaternion.Inverse(root0) * headBone.rotation;
                        headPlayRel0 = Quaternion.Inverse(localRig.transform.rotation) * head.rotation;

                        armRoot0L = Quaternion.Inverse(root0) * armRootL.rotation;
                        armMid0L  = Quaternion.Inverse(root0) * armMidL.rotation;
                        armDir0L  = Quaternion.Inverse(root0) * (armMidL.position - armRootL.position).normalized;
                        armPlane0L = Quaternion.Inverse(root0) *
                                     Vector3.Cross(armMidL.position - armRootL.position,
                                                   armEndL.position - armMidL.position).normalized;
                        armL1L = Vector3.Distance(armRootL.position, armMidL.position);
                        armL2L = Vector3.Distance(armMidL.position, armEndL.position);

                        armRoot0R = Quaternion.Inverse(root0) * armRootR.rotation;
                        armMid0R  = Quaternion.Inverse(root0) * armMidR.rotation;
                        armDir0R  = Quaternion.Inverse(root0) * (armMidR.position - armRootR.position).normalized;
                        armPlane0R = Quaternion.Inverse(root0) *
                                     Vector3.Cross(armMidR.position - armRootR.position,
                                                   armEndR.position - armMidR.position).normalized;
                        armL1R = Vector3.Distance(armRootR.position, armMidR.position);
                        armL2R = Vector3.Distance(armMidR.position, armEndR.position);
                    }
                    else
                    {
                        headBone = null;   // no rig to copy - it just keeps stalking
                        armRootL = armRootR = null;
                        mimic = false;
                        skinwalkerMimic = false;
                    }

                    GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, id, SkinwalkerVoice, "sw_found");
                    nextVoice = Time.time + Random.Range(6f, 11f);
                }
            }
            else
            {
                // ------------------------- MIMIC -------------------------
                // Stand at your back, feet on the floor, facing the way
                // you face.
                Vector3 stand = headPos - pFwd * 0.55f;
                float feetY;

                if (Physics.Raycast(new Vector3(stand.x, headPos.y + 1f, stand.z),
                                    Vector3.down, out RaycastHit ground, 6f))
                    feetY = ground.point.y;
                else
                    feetY = headPos.y - 1.15f;

                float follow = 1f - Mathf.Exp(-14f * Time.deltaTime);
                asset.position = Vector3.Lerp(asset.position, new Vector3(stand.x, feetY, stand.z), follow);
                asset.rotation = Quaternion.Slerp(asset.rotation,
                        Quaternion.LookRotation(pFwd) * Quaternion.Euler(0f, SkinwalkerYaw, 0f),
                        1f - Mathf.Exp(-12f * Time.deltaTime));

                // Your head turns, its head turns: same body-relative
                // motion, replayed on its neck.
                if (headBone != null)
                {
                    Quaternion playerHeadRel = Quaternion.Inverse(localRig.transform.rotation) * head.rotation;
                    headBone.rotation = asset.rotation * headRel0 *
                                        Quaternion.Inverse(headPlayRel0) * playerHeadRel;
                }

                // Your hands rise, its arms reach for where your hands
                // are - two-bone IK against your tracked hands.
                Vector3 handOffset = -pFwd * 0.55f;

                if (armRootL != null && localRig.leftHand != null && localRig.leftHand.rigTarget != null)
                {
                    SkinwalkerArmIK(asset.rotation, armRootL, armMidL, armEndL,
                            localRig.leftHand.rigTarget.transform.position + handOffset,
                            armRoot0L, armMid0L, armDir0L, armPlane0L, armL1L, armL2L);
                }

                if (armRootR != null && localRig.rightHand != null && localRig.rightHand.rigTarget != null)
                {
                    SkinwalkerArmIK(asset.rotation, armRootR, armMidR, armEndR,
                            localRig.rightHand.rigTarget.transform.position + handOffset,
                            armRoot0R, armMid0R, armDir0R, armPlane0R, armL1R, armL2R);
                }
            }

            // Whisper in the gaps.
            if (Time.time >= nextVoice && !SkinwalkerVoiceBusy(asset))
            {
                string line = SkinwalkerLines[Random.Range(0, SkinwalkerLines.Length)];
                GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, id, SkinwalkerVoice, line);
                nextVoice = Time.time + (mimic ? Random.Range(6f, 11f) : Random.Range(9f, 17f));
            }

            // Everyone else watches the same walk on a quarter-second
            // cadence - the pattern the rising picture already uses.
            if (Time.time >= nextSync)
            {
                nextSync = Time.time + 0.25f;
                GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, asset.position);
                GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.Others, id, asset.rotation);
            }
        }
    }

    // Two-bone reach: swing the arm root's rest direction onto the line
    // to the target, then bend the elbow by the law-of-cosines angle
    // around the axis that matches the rest bend plane - so the elbow
    // points the way it always did, whatever the pose was at capture.
    private static void SkinwalkerArmIK(Quaternion rootRot, Transform root, Transform mid, Transform end,
                                        Vector3 target, Quaternion rootRest, Quaternion midRest,
                                        Vector3 dirRest, Vector3 planeRest, float l1, float l2)
    {
        Vector3 origin  = root.position;
        Vector3 toT     = target - origin;
        float   reach   = toT.magnitude;

        if (reach < 0.0001f || l1 < 0.0001f || l2 < 0.0001f)
            return;

        Vector3 v = toT / reach;
        reach = Mathf.Clamp(reach, Mathf.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.01f);

        float cosAlpha = Mathf.Clamp((l1 * l1 + reach * reach - l2 * l2) / (2f * l1 * reach), -1f, 1f);
        float cosBeta  = Mathf.Clamp((l1 * l1 + l2 * l2 - reach * reach) / (2f * l1 * l2), -1f, 1f);
        float alpha    = Mathf.Acos(cosAlpha) * Mathf.Rad2Deg;
        float beta     = 180f - Mathf.Acos(cosBeta) * Mathf.Rad2Deg;

        Vector3 axis = Vector3.Cross(v, Vector3.up);
        if (axis.sqrMagnitude < 0.0001f)
            axis = Vector3.Cross(v, Vector3.right);
        axis.Normalize();

        // Bend the way the rest pose bends: the applied bend
        // (-s * beta around axis) must wind like the captured plane.
        Vector3 planeNow = rootRot * planeRest;
        float s = Vector3.Dot(axis, planeNow) < 0f ? 1f : -1f;

        Vector3 dir1 = Quaternion.AngleAxis(s * alpha, axis) * v;
        Quaternion swing = Quaternion.FromToRotation(rootRot * dirRest, dir1);

        root.rotation = swing * (rootRot * rootRest);
        mid.rotation  = Quaternion.AngleAxis(-s * beta, axis) * swing * (rootRot * midRest);
    }

    private static bool SkinwalkerVoiceBusy(Transform asset)
    {
        Transform source = asset.Find(SkinwalkerVoice);
        AudioSource audio = source != null ? source.GetComponent<AudioSource>() : null;
        return audio != null && audio.isPlaying;
    }

    // ---------------------------------------------------------------------
    // King Minos: the ultrakill boss standing three metres in front of
    // you, playing his song under a beam of light. The bundle is this
    // repo's bundles/riftix_minos (NOT "minos": Seralyth's ServerData
    // already hosts an unrelated bundle under that name and those URLs
    // are tried before ours, so the spawn found no MinosP* prefab in it).
    // Five pose prefabs (MinosP1..P5) plus the mp3, built at life size
    // with the pivot on the floor. The owner picks a pose at random and
    // sends its name - never the bone rotations - so every client
    // instantiates the same stance. When the clip runs out the owner
    // fires "minosflash", which blinds the whole room (see
    // Console.MinosFlash).
    // ---------------------------------------------------------------------

    private const string MinosBundle = "riftix_minos";
    private const string MinosSound  = "Song";
    private const string MinosClip   = "MinosSong";

    // The five stance prefabs baked into bundles/riftix_minos by MinosBuild.cs.
    private static readonly string[] MinosPoses = { "MinosP1", "MinosP2", "MinosP3", "MinosP4", "MinosP5", };

    private static int minosAssetId = -1;

    public static string KingMinosDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("King Minos");

        return
                $"King Minos: {(button != null && button.enabled
                                        ? "<color=green>ON</color>"
                                        : "<color=red>OFF</color>")}";
    }

    public static void SpawnKingMinos()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("King Minos");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("King Minos");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Same placement as the Travis statue: three metres ahead, feet on
        // whatever the floor ray hits, turned to face you.
        Vector3 position = head.position + forward * SpawnDistance;

        if (Physics.Raycast(head.position + (forward * SpawnDistance), Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        // One stance per spawn, picked by the owner so the whole room
        // agrees on it: the prefab name crosses the wire, not the pose.
        string pose = MinosPoses[Random.Range(0, MinosPoses.Length)];

        minosAssetId = GTConsole.GetFreeAssetID();

        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, MinosBundle, pose, minosAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, minosAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, minosAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, minosAssetId, rotation);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, minosAssetId, MinosSound, MinosClip);

        NotifiLib.SendNotification("King Minos spawned.");

        CoroutineManager.Instance.StartCoroutine(ResendKingMinos());
        CoroutineManager.Instance.StartCoroutine(MinosSongWatcher(minosAssetId));
    }

    public static void RemoveKingMinos()
    {
        DestroyAsset(minosAssetId);

        minosAssetId = -1;
    }

    // Re-send the placement at twelve seconds for anyone still pulling
    // the bundle. The sound is deliberately left out: replaying it would
    // restart the 63 second song and push the end-of-song flash out by
    // another minute.
    private static IEnumerator ResendKingMinos()
    {
        int id = minosAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || minosAssetId != id || !Alive(id))
            yield break;

        Transform king = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, king.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, king.rotation);
    }

    // Runs on the owner only: waits out the baked clip, then fires the
    // networked flash at where Minos is standing. Aborts quietly if the
    // statue is removed or replaced first.
    private static IEnumerator MinosSongWatcher(int id)
    {
        float giveUp = Time.time + 90f;

        // The asset lands whenever its bundle finishes downloading
        // (Console gives each command up to ten seconds).
        while (Time.time < giveUp && (id < 0 || minosAssetId != id || !Alive(id)))
            yield return null;

        if (id < 0 || minosAssetId != id || !Alive(id))
            yield break;

        Transform song = GTConsole.ConsoleAssets[id].AssetObject.transform.Find(MinosSound);

        if (song == null || !song.TryGetComponent(out AudioSource source) || source.clip == null)
            yield break;

        // playOnAwake starts it on instantiate; wait until it is actually
        // running, then until the 63 second clip (the 0:27-1:30 stretch of
        // the Minos Prime intro animation) runs out.
        while (Time.time < giveUp && minosAssetId == id && Alive(id) && !source.isPlaying)
            yield return null;

        bool started = source.isPlaying;

        while (Time.time < giveUp && minosAssetId == id && Alive(id) && source.isPlaying)
            yield return null;

        if (!started || minosAssetId != id || !Alive(id))
            yield break;

        Vector3 flashAt = GTConsole.ConsoleAssets[id].AssetObject.transform.position;

        GTConsole.ExecuteCommand("minosflash", ReceiverGroup.All, flashAt);
    }

    // ---------------------------------------------------------------------
    // Ripper: grab a player out of the air, hold them helpless, then tear
    // them apart with both hands. The hold runs on the VICTIM's own client
    // - locomotion is cut and the body is dragged under the grabbing hand
    // every frame - so their normal position sync carries the hold to every
    // other client without a stream of teleport events. The tear is one
    // networked command: gore, lightning, shake, headline and the kick to
    // the lobby all land on every screen at once.
    // ---------------------------------------------------------------------

    // Grab: either hand this close to the victim's body, head or hands.
    private const float RipGrabRange = 0.75f;
    // The second hand closing this close to one of their hands = that arm.
    private const float RipArmRange = 0.55f;
    // Failsafes: nobody stays frozen past this (an admin victim can refuse
    // the kick), and a grabber who vanishes gets three seconds of grace
    // before their victim drops out of the air.
    private const float RipFreezeMax    = 15f;
    private const float RipGrabberGrace = 3f;

    // Wire actions for the "riper" command.
    private const int RipActionGrab = 0;
    private const int RipActionDrop = 1;
    private const int RipActionHalf = 2;
    private const int RipActionArmL = 3;
    private const int RipActionArmR = 4;

    // victim actor -> grabber actor, kept on every client so two ripers
    // cannot claim the same player.
    private static readonly Dictionary<int, int> ripHeldBy = new();

    // Grabber side (only while the switch is on).
    private static bool ripHolding;
    private static int  ripVictimActor = -1;
    private static int  ripHoldHand; // the grabbing hand: 0 left, 1 right
    private static bool ripWasGripL;
    private static bool ripWasGripR;
    private static bool ripOtherWasGrip;

    // Victim side (forced on us by the grabber's command).
    private static bool    ripFrozen;
    private static int     ripFrozenBy = -1;
    private static int     ripFrozenHand;
    private static float   ripFrozenAt;
    private static float   ripGrabberSeenAt;
    private static bool    ripLocoWasEnabled;

    // The rigidbodies' own kinematic state, captured on the FIRST
    // freeze: FreezeRb makes them kinematic and nothing in the game
    // ever undoes that, so without this the first grab left the
    // victim's physics kinematic for the rest of the session.
    private static bool    ripRbPlayerCaptured;
    private static bool    ripRbPlayerWasKinematic;
    private static bool    ripRbTaggerCaptured;
    private static bool    ripRbTaggerWasKinematic;
    private static Vector3 ripHeadOffset;
    private static Vector3 ripFollowPos;
    private static bool    ripFollowInit;

    // Bodies replaced by gore on this screen, with the renderers to put
    // back and the moment they may show again.
    private static readonly Dictionary<VRRig, (Renderer[] rends, float until)> ripHidden = new();

    public static string RipperDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Ripper");

        if (button == null || !button.enabled)
            return "Ripper: <color=red>OFF</color>";

        return ripHolding
                   ? "Ripper: <color=green>ON</color> <color=yellow>- holding!</color>"
                   : "Ripper: <color=green>ON</color>";
    }

    public static void EnableRipper()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Ripper");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        // A grip already squeezed must not read as a fresh grab press.
        ripWasGripL = ControllerInputPoller.instance.leftGrab;
        ripWasGripR = ControllerInputPoller.instance.rightGrab;

        NotifiLib.SendNotification(
                "Ripper ready: grip near a player to grab them, then grip with your other hand on them to rip.");
    }

    public static void DisableRipper()
    {
        if (ripHolding)
            SendRip(RipActionDrop, ripVictimActor, 0);

        ripHolding     = false;
        ripVictimActor = -1;
        dummyHeld      = false;
    }

    private static void SendRip(int action, int victimActor, int extra) =>
            GTConsole.ExecuteCommand("riper", ReceiverGroup.All, action, victimActor, extra);

    // One command in, three jobs out: remember the hold on every screen,
    // freeze the victim if that is us, and turn a tear into local gore.
    public static void OnRipperEvent(int action, int victimActor, int extra, int senderActor)
    {
        switch (action)
        {
            case RipActionGrab:
                ripHeldBy[victimActor] = senderActor;

                if (victimActor == PhotonNetwork.LocalPlayer.ActorNumber)
                    RipStartFrozen(senderActor, extra);

                break;

            case RipActionDrop:
                ripHeldBy.Remove(victimActor);

                if (victimActor == PhotonNetwork.LocalPlayer.ActorNumber)
                    RipUnfreeze();

                break;

            default:
                ripHeldBy.Remove(victimActor);
                RipApply(victimActor, action);

                break;
        }
    }

    // The victim's client: cut locomotion and physics, then drag the body
    // under the grabber's hand each frame - their own sync does the rest.
    private static void RipStartFrozen(int grabberActor, int grabberHand)
    {
        // We were holding somebody when we got caught: let them fall first.
        if (ripHolding)
        {
            SendRip(RipActionDrop, ripVictimActor, 0);
            ripHolding     = false;
            ripVictimActor = -1;
        }

        GTPlayer player = GTPlayer.Instance;

        if (player == null)
            return;

        // Only the FIRST freeze may capture the locomotion state. A
        // second grab while somebody is already frozen sees
        // player.enabled == false (the frozen tick holds it down) and
        // would store false - the unfreeze would then leave GTPlayer
        // disabled, and nothing in the game ever re-enables it: the
        // victim could not move for the rest of the session.
        if (!ripFrozen)
        {
            ripLocoWasEnabled = player.enabled;

            // Same first-capture rule for the rigidbodies: record what
            // they were BEFORE we froze them, so the unfreeze puts them
            // back exactly as they were.
            Rigidbody playerRb = player.GetComponent<Rigidbody>();

            ripRbPlayerCaptured     = playerRb != null;
            ripRbPlayerWasKinematic = ripRbPlayerCaptured && playerRb.isKinematic;

            Rigidbody taggerRb =
                    GorillaTagger.Instance != null ? GorillaTagger.Instance.rigidbody : null;

            ripRbTaggerCaptured     = taggerRb != null;
            ripRbTaggerWasKinematic = ripRbTaggerCaptured && taggerRb.isKinematic;
        }

        ripFrozen         = true;
        ripFrozenBy       = grabberActor;
        ripFrozenHand     = grabberHand;
        ripFrozenAt       = Time.time;
        ripGrabberSeenAt  = Time.time;
        ripFollowInit     = false;

        Transform head = GorillaTagger.Instance != null && GorillaTagger.Instance.headCollider != null
                                 ? GorillaTagger.Instance.headCollider.transform
                                 : null;

        // Where the head sits relative to the player root, so the grabber's
        // fist ends up at the collar rather than inside the skull.
        ripHeadOffset = head != null
                                ? head.position - player.transform.position
                                : Vector3.up * 1.4f;

        NotifiLib.SendNotification("<color=red>You are grabbed!</color> You cannot move until they let go.");
    }

    private static void RipUnfreeze()
    {
        if (!ripFrozen)
            return;

        ripFrozen     = false;
        ripFrozenBy   = -1;
        ripFollowInit = false;

        GTPlayer player = GTPlayer.Instance;

        if (player != null && player.enabled != ripLocoWasEnabled)
            player.enabled = ripLocoWasEnabled;

        // Put the rigidbodies back the way they were found. The old
        // code called FreezeRb here - which only ever SETS kinematic -
        // so the first rip left both bodies kinematic forever.
        Rigidbody playerRb = player != null ? player.GetComponent<Rigidbody>() : null;

        if (ripRbPlayerCaptured && playerRb != null && !ripRbPlayerWasKinematic &&
            playerRb.isKinematic)
        {
            playerRb.linearVelocity  = Vector3.zero;
            playerRb.angularVelocity = Vector3.zero;
            playerRb.isKinematic     = false;
        }

        ripRbPlayerCaptured = false;

        Rigidbody taggerRb = GorillaTagger.Instance != null ? GorillaTagger.Instance.rigidbody : null;

        if (ripRbTaggerCaptured && taggerRb != null && !ripRbTaggerWasKinematic &&
            taggerRb.isKinematic)
        {
            taggerRb.linearVelocity  = Vector3.zero;
            taggerRb.angularVelocity = Vector3.zero;
            taggerRb.isKinematic     = false;
        }

        ripRbTaggerCaptured = false;

        ripHeldBy.Remove(PhotonNetwork.LocalPlayer.ActorNumber);
    }

    private static void FreezeRb(Rigidbody rb)
    {
        if (rb == null || rb.isKinematic)
            return;

        rb.linearVelocity  = Vector3.zero;
        rb.angularVelocity = Vector3.zero;
        rb.isKinematic     = true;
    }

    private static void RipTickFrozen()
    {
        GTPlayer player  = GTPlayer.Instance;
        VRRig    grabber = GTConsole.GetVRRigFromActor(ripFrozenBy);

        if (grabber != null)
            ripGrabberSeenAt = Time.time;

        // Failsafe first: a vanished grabber or an unkickable victim must
        // never leave a player suspended for the rest of the room.
        if (Time.time - ripFrozenAt    > RipFreezeMax ||
            Time.time - ripGrabberSeenAt > RipGrabberGrace)
        {
            RipUnfreeze();

            return;
        }

        if (player == null || grabber == null)
            return;

        Transform hand = ripFrozenHand == 0
                                 ? grabber.leftHandTransform
                                 : grabber.rightHandTransform;

        if (hand == null)
            return;

        if (player.enabled)
            player.enabled = false;

        FreezeRb(player.GetComponent<Rigidbody>());
        FreezeRb(GorillaTagger.Instance != null ? GorillaTagger.Instance.rigidbody : null);

        Vector3 wanted = hand.position - ripHeadOffset + Vector3.down * 0.15f;

        if (!ripFollowInit)
        {
            ripFollowPos  = player.transform.position;
            ripFollowInit = true;
        }

        // Tight exponential follow: the remote hand jitters a little, the
        // held body should not shake along with it.
        float k = 1f - Mathf.Exp(-20f * Time.deltaTime);

        ripFollowPos       = Vector3.Lerp(ripFollowPos, wanted, k);
        player.transform.position = ripFollowPos;
    }

    private static void RipTickGrabber()
    {
        bool gripL, gripR;

        try
        {
            gripL = ControllerInputPoller.instance.leftGrab;
            gripR = ControllerInputPoller.instance.rightGrab;
        }
        catch
        {
            return;
        }

        bool freshL = gripL && !ripWasGripL;
        bool freshR = gripR && !ripWasGripR;

        ripWasGripL = gripL;
        ripWasGripR = gripR;

        if (ripHolding)
        {
            bool holdGrip   = ripHoldHand == 0 ? gripL : gripR;
            bool otherGrip  = ripHoldHand == 0 ? gripR : gripL;
            bool otherFresh = otherGrip && !ripOtherWasGrip;

            ripOtherWasGrip = otherGrip;

            // Let go and they drop back to the ground.
            if (!holdGrip)
            {
                SendRip(RipActionDrop, ripVictimActor, 0);
                ripHolding     = false;
                ripVictimActor = -1;

                return;
            }

            // The other hand closes ON them: tear - their arm if the hand
            // found one of theirs, otherwise straight down the middle.
            if (otherFresh)
            {
                VRRig     held   = GTConsole.GetVRRigFromActor(ripVictimActor);
                Transform other  = ripHoldHand == 0
                                            ? GorillaTagger.Instance.rightHandTransform
                                            : GorillaTagger.Instance.leftHandTransform;

                if (held != null && other != null &&
                    Vector3.Distance(other.position, RipCentre(held)) < RipGrabRange * 1.4f)
                {
                    float toLeft = held.leftHandTransform != null
                                           ? Vector3.Distance(other.position, held.leftHandTransform.position)
                                           : float.MaxValue;
                    float toRight = held.rightHandTransform != null
                                            ? Vector3.Distance(other.position, held.rightHandTransform.position)
                                            : float.MaxValue;

                    int action = toLeft < RipArmRange && toLeft <= toRight
                                         ? RipActionArmL
                                         : toRight < RipArmRange
                                                 ? RipActionArmR
                                                 : RipActionHalf;

                    RipFinish(held, action);
                }
            }

            return;
        }

        // Holding the practice dummy: same grip rules, no network at all.
        if (dummyHeld)
        {
            DummyHoldTick(gripL, gripR);

            return;
        }

        if (!freshL && !freshR)
            return;

        // Re-gated on every grab, not just at switch enable: the admin
        // list syncs live, and the ripper ends in a networked silkick -
        // every sibling feature (scythe, sword, SSG, BFG, shield)
        // re-checks LocalAdminAccess at hit time for the same reason.
        if (!HamburburData.LocalAdminAccess)
            return;

        // A fresh grip near somebody starts the grab.
        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger == null)
            return;

        VRRig victim = null;
        float best   = RipGrabRange;
        int   hand   = 0;

        if (freshL && tagger.leftHandTransform != null)
            TryRipVictim(tagger.leftHandTransform.position, ref victim, ref best, ref hand, 0);

        if (freshR && tagger.rightHandTransform != null)
            TryRipVictim(tagger.rightHandTransform.position, ref victim, ref best, ref hand, 1);

        // No player in reach - see if it's the practice dummy instead.
        if (victim == null || victim.Creator == null)
        {
            TryGrabDummy(freshL, freshR, gripL, gripR, tagger);

            return;
        }

        ripHolding      = true;
        ripVictimActor  = victim.Creator.ActorNumber;
        ripHoldHand     = hand;
        // If the other hand is already squeezed it must open again before
        // a rip can start - grabbing with both hands at once must not tear.
        ripOtherWasGrip = hand == 0 ? gripR : gripL;

        SendRip(RipActionGrab, ripVictimActor, ripHoldHand);

        try
        {
            GorillaTagger.Instance.StartVibration(hand == 0, GorillaTagger.Instance.tagHapticStrength,
                    GorillaTagger.Instance.tagHapticDuration);
        }
        catch
        {
            // ignored - haptics are garnish
        }

        NotifiLib.SendNotification(
                "Grabbed " + victim.Creator.NickName + " - grip with your other hand on them to rip!");
    }

    private static void TryRipVictim(Vector3 at, ref VRRig victim, ref float best, ref int hand, int handIndex)
    {
        IReadOnlyList<VRRig> rigs = VRRigCache.ActiveRigs;

        for (int i = 0; i < rigs.Count; i++)
        {
            VRRig rig = rigs[i];

            if (rig == null || rig.isLocal || rig.Creator == null)
                continue;

            // Somebody is already holding this one.
            if (ripHeldBy.ContainsKey(rig.Creator.ActorNumber))
                continue;

            float d = float.MaxValue;

            if (rig.headMesh != null)
                d = Mathf.Min(d, Vector3.Distance(at, rig.headMesh.transform.position));

            if (rig.bodyTransform != null)
                d = Mathf.Min(d, Vector3.Distance(at, rig.bodyTransform.position));

            if (rig.leftHandTransform != null)
                d = Mathf.Min(d, Vector3.Distance(at, rig.leftHandTransform.position));

            if (rig.rightHandTransform != null)
                d = Mathf.Min(d, Vector3.Distance(at, rig.rightHandTransform.position));

            if (d < best)
            {
                best   = d;
                victim = rig;
                hand   = handIndex;
            }
        }
    }

    // The grabber side of the tear: the gore command, then the room-wide
    // drama (lightning, shake, headline) and the delayed kick.
    private static void RipFinish(VRRig victim, int action)
    {
        int    actor = ripVictimActor;
        string nick  = victim.Creator != null ? victim.Creator.NickName : "a player";
        string id    = victim.Creator != null ? victim.Creator.UserId : null;

        ripHolding     = false;
        ripVictimActor = -1;

        SendRip(action, actor, 0);

        Vector3 centrePos = RipCentre(victim);

        GTConsole.ExecuteCommand("strike", ReceiverGroup.All, centrePos);
        GTConsole.ExecuteCommand("strike", ReceiverGroup.All, centrePos + Random.insideUnitSphere * 1.5f);
        GTConsole.ExecuteCommand("shake", ReceiverGroup.All, 0.35f, 1.1f, false);
        GTConsole.ExecuteCommand("notify", ReceiverGroup.All, nick + " was ripped apart!");

        // The kick is moderation: admin-gated at fire time, so losing
        // the admin entry mid-session disarms the silkick even if the
        // hold started while it was still granted.
        if (!string.IsNullOrEmpty(id) && HamburburData.LocalAdminAccess)
            CoroutineManager.Instance.StartCoroutine(RipKick(id, 0.6f));
    }

    // The body is already gore on every screen; half a second later the
    // victim lands in the lobby. Admins refuse the kick - their freeze
    // has its own failsafe.
    private static IEnumerator RipKick(string userId, float delay)
    {
        // The room the tear happened in: a room change inside the delay
        // must not fire a silkick for a user id that belongs to the
        // previous room.
        string room = PhotonNetwork.CurrentRoom != null ? PhotonNetwork.CurrentRoom.Name : null;

        yield return new WaitForSeconds(delay);

        if (!PhotonNetwork.InRoom)
            yield break;

        if (PhotonNetwork.CurrentRoom == null || PhotonNetwork.CurrentRoom.Name != room)
            yield break;

        GTConsole.ExecuteCommand("silkick", ReceiverGroup.All, userId);
    }

    // The delayed unfreeze carries the generation it was scheduled for:
    // if the victim was re-grabbed inside the delay window, ripFrozenAt
    // has moved on and this stale release must stand down - otherwise it
    // drops the NEW hold and (with the old capture bug) locked the
    // victim's locomotion off for good.
    private static IEnumerator RipVictimRelease(float delay, float token)
    {
        yield return new WaitForSeconds(delay);

        if (ripFrozen && Mathf.Abs(ripFrozenAt - token) < 0.001f)
            RipUnfreeze();
    }

    // Every screen that receives the tear: hide the real body, throw the
    // gore, thump the haptics. Nothing extra crosses the network - each
    // client builds its own pieces from the shared command.
    private static void RipApply(int victimActor, int action)
    {
        VRRig victim = GTConsole.GetVRRigFromActor(victimActor);

        if (victim == null)
            return;

        // The body is replaced by gore for a couple of seconds; the tick
        // re-asserts the hide because GT keeps re-enabling renderers.
        Renderer[] rends = victim.GetComponentsInChildren<Renderer>(true);

        foreach (Renderer r in rends)
            r.enabled = false;

        ripHidden[victim] = (rends, Time.time + 2.5f);

        Vector3 centre = RipCentre(victim);
        Vector3 facing = victim.transform.forward;

        if (facing.sqrMagnitude < 0.001f)
            facing = Vector3.forward;

        // Where the body actually is, taken from the renderer bounds so
        // the chunks come out of a chest rather than out of the head.
        Renderer bodyRend = victim.bodyRenderer != null
                                    ? victim.bodyRenderer.GetComponentInChildren<Renderer>(true)
                                    : null;

        Bounds body = bodyRend != null
                              ? bodyRend.bounds
                              : new Bounds(centre - Vector3.up * 0.8f, new Vector3(0.5f, 1.7f, 0.4f));

        float height = body.size.y;
        Vector3 chest = new(body.center.x, body.min.y + height * 0.66f, body.center.z);
        Vector3 hips  = new(body.center.x, body.min.y + height * 0.30f, body.center.z);

        if (action == RipActionHalf)
        {
            // Two halves: the top cartwheels away, the legs drop.
            RipChunk(chest, new Vector3(body.size.x * 1.15f, height * 0.34f, body.size.z * 1.15f),
                    facing * 1.6f + Vector3.up * 3.8f + Random.insideUnitSphere * 1.3f);
            RipChunk(hips, new Vector3(body.size.x * 1.05f, height * 0.32f, body.size.z * 1.05f),
                    facing * 1.0f + Vector3.down * 1.2f + Random.insideUnitSphere * 1.0f);

            // Limbs and ribs torn off along with the halves - a much
            // messier tear than the two clean pieces it used to be.
            for (int i = 0; i < 7; i++)
            {
                Vector3 from = i % 2 == 0 ? chest : hips;

                RipChunk(from + Random.insideUnitSphere * 0.25f,
                        new Vector3(0.13f, Random.Range(0.14f, 0.34f), 0.13f),
                        Random.insideUnitSphere * 6.5f + Vector3.up * 3.2f,
                        i % 3 == 0 ? PrimitiveType.Sphere : PrimitiveType.Capsule);
            }
        }
        else
        {
            // One arm, torn out at the shoulder and spun away.
            Transform hand = action == RipActionArmL
                                     ? victim.leftHandTransform
                                     : victim.rightHandTransform;

            Vector3 shoulder = hand != null
                                       ? (chest + hand.position) * 0.5f
                                       : chest + (action == RipActionArmL ? Vector3.left : Vector3.right) * 0.25f;

            Vector3 fling = hand != null
                                    ? (hand.position - chest).normalized * 5f
                                    : facing * 3f;

            RipChunk(shoulder, new Vector3(0.14f, height * 0.17f, 0.14f),
                    fling + Vector3.up * 1.5f + Random.insideUnitSphere * 1.5f);

            // Shreds of shoulder and hand meat scatter with it.
            for (int i = 0; i < 5; i++)
                RipChunk(shoulder + Random.insideUnitSphere * 0.18f,
                        Vector3.one * Random.Range(0.07f, 0.17f),
                        fling * Random.Range(0.4f, 1.1f) + Random.insideUnitSphere * 5f + Vector3.up * 2f,
                        i % 2 == 0 ? PrimitiveType.Sphere : PrimitiveType.Capsule);
        }

        RipBurst(chest);
        RipBurst(hips);
        CoroutineManager.Instance.StartCoroutine(RipGoreRain(centre, facing));

        try
        {
            GorillaTagger.Instance.StartVibration(true, GorillaTagger.Instance.tagHapticStrength, 1f);
            GorillaTagger.Instance.StartVibration(false, GorillaTagger.Instance.tagHapticStrength, 1f);
        }
        catch
        {
            // ignored
        }

        // The victim's own screen unfreezes shortly after the tear: the
        // kick either takes them away or (for an admin) fails, and in
        // both cases they must not stay suspended.
        if (victimActor == PhotonNetwork.LocalPlayer.ActorNumber)
            CoroutineManager.Instance.StartCoroutine(RipVictimRelease(1.5f, ripFrozenAt));
    }

    private static Vector3 RipCentre(VRRig rig)
    {
        if (rig.headMesh != null)
            return rig.headMesh.transform.position;

        if (rig.bodyTransform != null)
            return rig.bodyTransform.position;

        return rig.transform.position;
    }

    private static void RipChunk(Vector3 position, Vector3 scale, Vector3 velocity, PrimitiveType shape = PrimitiveType.Capsule)
    {
        GameObject chunk = GameObject.CreatePrimitive(shape);
        chunk.name                = "RIFTIX_RipChunk";
        chunk.transform.position  = position;
        chunk.transform.localScale = scale;
        chunk.transform.rotation  = Random.rotation;

        Renderer rend = chunk.GetComponent<Renderer>();

        if (rend != null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Standard")
                            ?? Shader.Find("Sprites/Default");

            Material flesh = new(shader);

            // Raw meat: mostly dark red, the odd brighter sinew chunk.
            Color meat = Random.value > 0.75f
                                 ? new Color(0.65f, 0.10f, 0.10f)
                                 : new Color(Random.Range(0.30f, 0.50f), 0.03f, 0.03f);

            if (flesh.HasProperty("_BaseColor"))
                flesh.SetColor("_BaseColor", meat);

            if (flesh.HasProperty("_Color"))
                flesh.SetColor("_Color", meat);

            SetFxMaterial(rend, flesh);
        }

        Rigidbody rb = chunk.AddComponent<Rigidbody>();
        rb.mass            = 12f;
        rb.linearVelocity  = velocity;
        rb.angularVelocity = Random.insideUnitSphere * 22f;

        Object.Destroy(chunk, 5f);
    }

    // The second wave: gibs rain out of the tear for about a second after
    // the body comes apart, so the mess keeps coming down after the big
    // pieces have landed.
    private static IEnumerator RipGoreRain(Vector3 centre, Vector3 facing)
    {
        for (int wave = 0; wave < 5; wave++)
        {
            yield return new WaitForSeconds(0.1f);

            if (centre == Vector3.zero)
                yield break;

            for (int i = 0; i < 6; i++)
                RipChunk(centre + Random.insideUnitSphere * 0.3f,
                        Vector3.one * Random.Range(0.05f, 0.15f),
                        facing * Random.Range(0.5f, 3f) + Random.insideUnitSphere * 5f + Vector3.up * 2.5f,
                        i % 2 == 0 ? PrimitiveType.Sphere : PrimitiveType.Capsule);
        }
    }

    private static void RipBurst(Vector3 position)
    {
        // Three overlapping bursts: a fast red mist, a heavier spray of
        // dark blood, and a lingering cloud hanging where the body was.
        SpawnBloodMist(position, 140, new Color(0.80f, 0.02f, 0.02f, 0.9f),
                new ParticleSystem.MinMaxCurve(2f, 9f), new ParticleSystem.MinMaxCurve(0.05f, 0.35f), 0.6f);
        SpawnBloodMist(position, 90, new Color(0.35f, 0.01f, 0.01f, 0.95f),
                new ParticleSystem.MinMaxCurve(1f, 5f), new ParticleSystem.MinMaxCurve(0.10f, 0.45f), 1.6f);
        SpawnBloodMist(position, 60, new Color(0.55f, 0.03f, 0.03f, 0.45f),
                new ParticleSystem.MinMaxCurve(0.2f, 1.4f), new ParticleSystem.MinMaxCurve(0.30f, 0.80f), 3.2f);
    }

    private static void SpawnBloodMist(Vector3 position, int count, Color colour,
            ParticleSystem.MinMaxCurve speed, ParticleSystem.MinMaxCurve size, float lifetime)
    {
        GameObject burst = new("RIFTIX_RipBlood");
        burst.transform.position = position + Random.insideUnitSphere * 0.15f;

        ParticleSystem particles = burst.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = particles.main;
        main.loop            = false;
        main.playOnAwake     = true;
        main.duration        = 0.6f;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(lifetime * 0.5f, lifetime);
        main.startSpeed      = speed;
        main.startSize       = size;
        main.startColor      = colour;
        main.gravityModifier = 1.4f;
        main.maxParticles    = count;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts([new ParticleSystem.Burst(0f, (short)count)]);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType       = ParticleSystemShapeType.Sphere;
        shape.radius          = 0.3f;
        shape.radiusThickness = 1f;

        Object.Destroy(burst, lifetime + 2f);
    }

    // Re-assert the hide every frame until the restore time, then put the
    // body back - or forget it if the rig is already gone with its owner.
    private static void RipTickHidden()
    {
        if (ripHidden.Count == 0)
            return;

        List<(VRRig rig, Renderer[] rends)> done = null;

        foreach (KeyValuePair<VRRig, (Renderer[] rends, float until)> entry in ripHidden)
        {
            if (entry.Key == null || Time.time >= entry.Value.until)
            {
                (done ??= new()).Add((entry.Key, entry.Value.rends));

                continue;
            }

            foreach (Renderer r in entry.Value.rends)
            {
                if (r != null && r.enabled)
                    r.enabled = false;
            }
        }

        if (done == null)
            return;

        foreach ((VRRig rig, Renderer[] rends) in done)
        {
            if (rig != null)
                foreach (Renderer r in rends)
                {
                    if (r != null)
                        r.enabled = true;
                }

            ripHidden.Remove(rig);
        }
    }

    // Room is changing: every trace of an active grab dies with it.
    private static void RipperReset()
    {
        ripHolding     = false;
        ripVictimActor = -1;
        ripWasGripL    = false;
        ripWasGripR    = false;

        ripHeldBy.Clear();

        foreach (KeyValuePair<VRRig, (Renderer[] rends, float until)> entry in ripHidden)
        {
            if (entry.Key == null)
                continue;

            foreach (Renderer r in entry.Value.rends)
            {
                if (r != null)
                    r.enabled = true;
            }
        }

        ripHidden.Clear();

        RipUnfreeze();
    }

    // Called from Console.Update every frame.
    public static void RipperTick()
    {
        try
        {
            if (!PhotonNetwork.InRoom)
                return;

            RipTickHidden();

            DummyTick();

            // Holds whose grabber left the room go stale.
            if (ripHeldBy.Count > 0)
            {
                List<int> stale = null;

                foreach (KeyValuePair<int, int> hold in ripHeldBy)
                {
                    bool present = false;

                    foreach (Player p in PhotonNetwork.PlayerList)
                    {
                        if (p.ActorNumber == hold.Value)
                        {
                            present = true;
                            break;
                        }
                    }

                    if (!present)
                        (stale ??= new List<int>()).Add(hold.Key);
                }

                if (stale != null)
                    foreach (int key in stale)
                        ripHeldBy.Remove(key);
            }

            // A held player does not grab - they are the one being held.
            if (ripFrozen)
            {
                RipTickFrozen();

                return;
            }

            ButtonInfo ripper = Buttons.GetIndex("Ripper");

            if (ripper == null || !ripper.enabled)
                return;

            RipTickGrabber();
        }
        catch
        {
            // never let an input hiccup break the frame
        }
    }

    // ---------------------------------------------------------------------
    // Practice dummy: a local grey mannequin for the Ripper to grab. Only
    // this client ever sees it - no command goes out - so it works as a
    // solo target anywhere. Grip near it (Ripper on) to grab, hold it in
    // the air, then grip with your other hand on it to tear it: arm off or
    // straight down the middle, same rules as a player. It reassembles
    // three seconds later.
    // ---------------------------------------------------------------------

    private const float DummyHeadHeight   = 1.45f;
    private const float DummyRespawnDelay = 3f;

    private static GameObject   dummyRoot;
    private static Renderer[]   dummyRends;
    private static Renderer     dummyArmL;
    private static Renderer     dummyArmR;
    private static Material     dummyMaterial;
    private static bool         dummyRipped;
    private static float        dummyRipUntil;
    private static bool         dummyHeld;
    private static int          dummyHand;
    private static bool         dummyOtherWasGrip;
    private static bool         dummyFollowInit;
    private static Vector3      dummyFollowPos;

    public static string DummyDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Dummy");

        if (button == null || !button.enabled || dummyRoot == null)
            return "Dummy: <color=red>OFF</color>";

        if (dummyRipped)
            return "Dummy: <color=green>ON</color> <color=yellow>- in pieces!</color>";

        return dummyHeld
                   ? "Dummy: <color=green>ON</color> <color=yellow>- held!</color>"
                   : "Dummy: <color=green>ON</color>";
    }

    public static void SpawnDummy()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Dummy");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        RemoveDummy();
        BuildDummy();

        if (dummyRoot == null)
        {
            SetSwitchOff("Dummy");
            NotifiLib.SendNotification("Could not place the dummy.");

            return;
        }

        NotifiLib.SendNotification(
                "Practice dummy spawned - turn on the Ripper and grip near it to grab it.");
    }

    public static void RemoveDummy()
    {
        dummyHeld      = false;
        dummyRipped    = false;
        dummyFollowInit = false;

        if (dummyRoot != null)
            Object.Destroy(dummyRoot);

        dummyRoot   = null;
        dummyRends  = null;
        dummyArmL   = null;
        dummyArmR   = null;

        if (dummyMaterial != null)
            Object.Destroy(dummyMaterial);

        dummyMaterial = null;
    }

    private static void BuildDummy()
    {
        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger == null || tagger.bodyCollider == null)
            return;

        Vector3 origin = tagger.bodyCollider.transform.position;

        // A random spot 2-4 m ahead, within +-75 degrees of the way you face.
        Vector3 fwd = Camera.main != null ? Camera.main.transform.forward
                                          : tagger.bodyCollider.transform.forward;

        fwd.y = 0f;

        if (fwd.sqrMagnitude < 0.001f)
            fwd = Vector3.forward;

        fwd.Normalize();

        Vector3 dir    = Quaternion.AngleAxis(Random.Range(-75f, 75f), Vector3.up) * fwd;
        Vector3 spawn  = origin + dir * Random.Range(2f, 4f);

        spawn.y = origin.y - 1.15f;

        dummyRoot = new GameObject("RIFTIX_Dummy");
        dummyRoot.transform.position = spawn;

        // Turn it to face you.
        Vector3 toPlayer = origin - spawn;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude > 0.001f)
            dummyRoot.transform.rotation = Quaternion.LookRotation(toPlayer);

        Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                        ?? Shader.Find("Standard")
                        ?? Shader.Find("Sprites/Default");

        dummyMaterial = new Material(shader);

        Color grey = new(0.55f, 0.55f, 0.58f);

        if (dummyMaterial.HasProperty("_BaseColor"))
            dummyMaterial.SetColor("_BaseColor", grey);

        if (dummyMaterial.HasProperty("_Color"))
            dummyMaterial.SetColor("_Color", grey);

        List<Renderer> parts = new();

        parts.Add(AddDummyPart(PrimitiveType.Capsule, new Vector3(0f, 0.95f, 0f),
                new Vector3(0.34f, 0.26f, 0.24f), Vector3.zero));

        parts.Add(AddDummyPart(PrimitiveType.Cube, new Vector3(0f, 1.27f, 0f),
                new Vector3(0.1f, 0.14f, 0.1f), Vector3.zero));

        parts.Add(AddDummyPart(PrimitiveType.Sphere, new Vector3(0f, DummyHeadHeight, 0f),
                new Vector3(0.26f, 0.26f, 0.26f), Vector3.zero));

        dummyArmL = AddDummyPart(PrimitiveType.Capsule, new Vector3(-0.33f, 0.95f, 0f),
                new Vector3(0.09f, 0.26f, 0.09f), new Vector3(0f, 0f, -25f));

        dummyArmR = AddDummyPart(PrimitiveType.Capsule, new Vector3(0.33f, 0.95f, 0f),
                new Vector3(0.09f, 0.26f, 0.09f), new Vector3(0f, 0f, 25f));

        parts.Add(dummyArmL);
        parts.Add(dummyArmR);

        parts.Add(AddDummyPart(PrimitiveType.Capsule, new Vector3(-0.12f, 0.45f, 0f),
                new Vector3(0.14f, 0.45f, 0.14f), Vector3.zero));

        parts.Add(AddDummyPart(PrimitiveType.Capsule, new Vector3(0.12f, 0.45f, 0f),
                new Vector3(0.14f, 0.45f, 0.14f), Vector3.zero));

        dummyRends = parts.ToArray();
        dummyRipped = false;
    }

    private static Renderer AddDummyPart(PrimitiveType type, Vector3 localPos, Vector3 scale,
            Vector3 localEuler)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name                 = "RIFTIX_DummyPart";
        part.transform.SetParent(dummyRoot.transform, false);
        part.transform.localPosition  = localPos;
        part.transform.localEulerAngles = localEuler;
        part.transform.localScale = scale;

        // The dummy is a target, not an obstacle - no colliders.
        Collider col = part.GetComponent<Collider>();

        if (col != null)
            Object.Destroy(col);

        Renderer rend = part.GetComponent<Renderer>();

        if (rend != null && dummyMaterial != null)
            rend.sharedMaterial = dummyMaterial;

        return rend;
    }

    private static Vector3 DummyCentre() =>
            dummyRoot != null
                ? dummyRoot.transform.position + Vector3.up * 0.95f
                : Vector3.zero;

    // Called from RipTickGrabber while the dummy is in hand: same grip
    // rules as holding a player - open the holding hand to drop it, close
    // the other hand ON it to tear it.
    private static void DummyHoldTick(bool gripL, bool gripR)
    {
        if (dummyRoot == null)
        {
            dummyHeld = false;

            return;
        }

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger == null)
            return;

        bool holdGrip   = dummyHand == 0 ? gripL : gripR;
        bool otherGrip  = dummyHand == 0 ? gripR : gripL;
        bool otherFresh = otherGrip && !dummyOtherWasGrip;

        dummyOtherWasGrip = otherGrip;

        // Let go: it hangs where you dropped it until the next grab.
        if (!holdGrip)
        {
            dummyHeld = false;

            return;
        }

        // Follow the holding hand, hanging just under it by the head.
        Transform hand = dummyHand == 0 ? tagger.leftHandTransform : tagger.rightHandTransform;

        if (hand != null)
        {
            Vector3 target = hand.position - Vector3.up * (DummyHeadHeight + 0.15f);

            if (!dummyFollowInit)
            {
                dummyFollowPos = target;
                dummyFollowInit = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-20f * Time.deltaTime);

                dummyFollowPos = Vector3.Lerp(dummyFollowPos, target, k);
            }

            dummyRoot.transform.position = dummyFollowPos;
        }

        if (otherFresh)
        {
            Transform other = dummyHand == 0
                                      ? tagger.rightHandTransform
                                      : tagger.leftHandTransform;

            if (other != null)
                TearDummy(DummyTearAction(other.position));
        }
    }

    // Arm if the tearing hand found one of its tips, down the middle else.
    private static int DummyTearAction(Vector3 at)
    {
        if (dummyRoot == null)
            return RipActionHalf;

        float toLeft  = Vector3.Distance(at, dummyRoot.transform.TransformPoint(-0.45f, 0.85f, 0f));
        float toRight = Vector3.Distance(at, dummyRoot.transform.TransformPoint(0.45f, 0.85f, 0f));

        return toLeft < RipArmRange && toLeft <= toRight
                   ? RipActionArmL
                   : toRight < RipArmRange
                           ? RipActionArmR
                           : RipActionHalf;
    }

    private static void TearDummy(int action)
    {
        if (dummyRoot == null || dummyRipped)
            return;

        Renderer[] targets;

        if (action == RipActionArmL && dummyArmL != null)
            targets = new[] { dummyArmL };
        else if (action == RipActionArmR && dummyArmR != null)
            targets = new[] { dummyArmR };
        else
        {
            action   = RipActionHalf;
            targets  = dummyRends;
        }

        Vector3 centre = DummyCentre();

        // Bounds first: they read zero the moment the parts are hidden.
        foreach (Renderer r in targets)
        {
            if (r == null)
                continue;

            Bounds b     = r.bounds;
            Vector3 fling = (b.center - centre).normalized * 4f + Vector3.up * 2f;

            RipChunk(b.center, b.size * 0.8f, fling);
        }

        if (action == RipActionHalf)
            RipBurst(centre);

        foreach (Renderer r in targets)
        {
            if (r != null)
                r.enabled = false;
        }

        dummyRipped   = true;
        dummyRipUntil = Time.time + DummyRespawnDelay;

        // Half leaves nothing to hold; an arm-off body stays in your grip.
        if (action == RipActionHalf)
            dummyHeld = false;

        try
        {
            GorillaTagger.Instance.StartVibration(dummyHand != 0,
                    GorillaTagger.Instance.tagHapticStrength,
                    GorillaTagger.Instance.tagHapticDuration);
        }
        catch
        {
            // ignored - haptics are garnish
        }

        NotifiLib.SendNotification(
                action == RipActionHalf
                    ? "Dummy torn in half! It reassembles in 3 seconds."
                    : "Dummy's arm torn off! It reassembles in 3 seconds.");
    }

    // No real victim in reach - see if it's the practice dummy instead.
    private static void TryGrabDummy(bool freshL, bool freshR, bool gripL, bool gripR,
            GorillaTagger tagger)
    {
        if (dummyRoot == null || dummyRipped || dummyHeld)
            return;

        if (!freshL && !freshR)
            return;

        Vector3 centre = DummyCentre();
        float   range  = RipGrabRange * 1.5f;

        float dL = freshL && tagger.leftHandTransform != null
                       ? Vector3.Distance(tagger.leftHandTransform.position, centre)
                       : float.MaxValue;

        float dR = freshR && tagger.rightHandTransform != null
                       ? Vector3.Distance(tagger.rightHandTransform.position, centre)
                       : float.MaxValue;

        int hand;

        if (dL < range && dL <= dR)
            hand = 0;
        else if (dR < range)
            hand = 1;
        else
            return;

        dummyHeld         = true;
        dummyHand         = hand;
        // If the other hand is already squeezed it must open again before
        // a rip can start - grabbing with both hands at once must not tear.
        dummyOtherWasGrip = hand == 0 ? gripR : gripL;
        dummyFollowInit   = false;

        try
        {
            GorillaTagger.Instance.StartVibration(hand == 0, GorillaTagger.Instance.tagHapticStrength,
                    GorillaTagger.Instance.tagHapticDuration);
        }
        catch
        {
            // ignored - haptics are garnish
        }

        NotifiLib.SendNotification(
                "Grabbed the dummy - hold it up, then grip with your other hand on it to rip!");
    }

    // Called from RipperTick: put the pieces back together when the timer
    // runs out.
    private static void DummyTick()
    {
        if (!dummyRipped || dummyRoot == null)
            return;

        if (Time.time < dummyRipUntil)
            return;

        foreach (Renderer r in dummyRends)
        {
            if (r != null)
                r.enabled = true;
        }

        dummyRipped = false;

        NotifiLib.SendNotification("The dummy reassembles.");
    }

    // ---------------------------------------------------------------------
    // Steam Icon: the glowing Steam logo, ported from OMMALLEYGT's other
    // menu (CXS). The asset comes from this repo's bundles/steamicon (a
    // prefab named SteamIcon with its sound baked in) - ServerData does not
    // host it, so Console's download falls back to RiftixAssetsURL.
    // ---------------------------------------------------------------------

    private static int steamIconId = -1;
    private static bool steamIconOnHand;
    private static Vector3 steamIconWorldSize = Vector3.one;
    private static Material[] steamIconMaterials;
    private static Light steamIconLight;
    private static ParticleSystem steamIconParticles;
    private static ParticleSystem steamIconSparks;
    private static TrailRenderer steamIconTrail;
    private static Texture2D steamParticleTexture;
    private static Texture2D shockwaveTexture;
    private static int steamIconAnchorMode;
    private static int steamIconMode;
    private static int steamIconColorTheme;

    // Which theme and which animation clock the icon on screen is drawing
    // with: the owner's own knobs, or the networked state for a room copy.
    private static int steamIconActiveColorTheme;
    private static float steamIconElapsed;
    private static int steamIconSizeMode = 1;
    private static bool steamIconSparksOn;
    private static Vector3 steamIconSmoothPos;
    private static bool steamIconHasSmoothPos;
    private static Vector3 steamIconFreePos;
    private static float steamIconSpin;
    private static float steamIconSpinBoost;
    private static GameObject steamIconShockwave;
    private static Material steamIconShockwaveMat;
    private static float steamIconShockwaveT;
    private static Vector3 steamIconShockwavePos;

    private static float steamIconSpinSpeed = 90f;
    private static float steamIconGlowMult = 1f;
    private static float steamIconFollowDist = 0.12f;
    private static float steamIconParticleMult = 1f;
    private static readonly float[] steamIconSizeScales = { 0.5f, 1f, 1.5f, 2f };

    // PhotonNetwork.Time is the room's shared clock: every client agrees on
    // the bob, orbit and glow phase, which is what lets a remote re-run the
    // owner's animation locally instead of receiving it frame by frame.
    private static float SteamIconClock => (float)PhotonNetwork.Time;

    // Animation time measured from the networked start epoch. Subtracted in
    // double first: Photon's time is TickCount based (can sit in the
    // millions), where float subtraction would quantise the bob into steps.
    private static float SteamIconElapsed(float startTime) => (float)(PhotonNetwork.Time - startTime);

    // When the owner spawned the icon - the epoch every client animates
    // from, so entrances, bob and base spin stay locked together.
    private static float steamIconStartTime;

    // The knobs as they travel over the network, keyed by asset id. The
    // owner also keeps one entry for its own icon (the broadcast runs
    // through the local half of ExecuteCommand too), but the owner path
    // reads the plain statics, so that copy is only used when forwarding
    // the state to a player who joins later.
    private static readonly Dictionary<int, SteamIconState> steamIconStates = new();

    // The networked icon this client animates when it is not the spawner.
    private static int steamIconRemoteId = -1;
    private static bool steamIconRemoteAdopted;

    // Everything a non-owner needs to draw the icon exactly like the
    // spawner does: anchor and motion mode, colour, size, sparks, and the
    // shared start clock.
    private readonly struct SteamIconState(int anchorMode, int moveMode, int colorTheme, int sizeMode, bool sparks, float startTime)
    {
        public int AnchorMode { get; } = anchorMode;
        public int MoveMode   { get; } = moveMode;
        public int ColorTheme { get; } = colorTheme;
        public int SizeMode   { get; } = sizeMode;
        public bool Sparks    { get; } = sparks;
        public float StartTime { get; } = startTime;
    }

    private static SteamIconState OwnerSteamIconState() =>
            new(steamIconAnchorMode, steamIconMode, steamIconColorTheme, steamIconSizeMode, steamIconSparksOn,
                    steamIconStartTime);

    // Console routes "steamiconstate" here for every receiver. Storing it
    // keyed by asset id means late joiners get the same snapshot their
    // Console sync replays the asset with.
    public static void ApplySteamIconState(int assetId, int anchorMode, int moveMode, int colorTheme, int sizeMode,
            int sparks, float startTime)
    {
        steamIconStates[assetId] = new SteamIconState(anchorMode, moveMode, colorTheme, sizeMode, sparks != 0,
                startTime);

        // Not the spawner: this is the icon we should animate from now on.
        if (steamIconId < 0)
            steamIconRemoteId = assetId;
    }

    // Console replays a steamicon asset to a joining player - hand the
    // state snapshot along with it so their copy animates too.
    public static void ForwardSteamIconState(int assetId, int targetActor)
    {
        if (steamIconStates.TryGetValue(assetId, out SteamIconState state))
            SendSteamIconState(assetId, state, targetActor);
    }

    // Broadcast the owner's current knobs; called on spawn, on every knob
    // turn and on the periodic resend that heals missed packets.
    private static void SendSteamIconState()
    {
        if (steamIconId < 0) return;

        SendSteamIconState(steamIconId, OwnerSteamIconState(), -1);
    }

    private static void SendSteamIconState(int assetId, SteamIconState state, int targetActor)
    {
        int sparks = state.Sparks ? 1 : 0;

        if (targetActor >= 0)
            GTConsole.ExecuteCommand("steamiconstate", targetActor, assetId, state.AnchorMode, state.MoveMode,
                    state.ColorTheme, state.SizeMode, sparks, state.StartTime);
        else
            GTConsole.ExecuteCommand("steamiconstate", ReceiverGroup.All, assetId, state.AnchorMode, state.MoveMode,
                    state.ColorTheme, state.SizeMode, sparks, state.StartTime);
    }

    private static Transform SteamIconAnchor
    {
        get
        {
            GorillaTagger tagger = GorillaTagger.Instance;
            if (tagger == null) return null;

            switch (steamIconAnchorMode)
            {
                case 1: return tagger.rightHandTransform;
                case 2: return tagger.headCollider != null ? tagger.headCollider.transform : null;
                default: return tagger.leftHandTransform;
            }
        }
    }

    public static string SteamIconDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Steam Icon");

        return
                $"Steam Icon: {(button != null && button.enabled
                                              ? "<color=green>ON</color>"
                                              : "<color=red>OFF</color>")}";
    }

    public static void SpawnSteamIcon()
    {
        if (!CanSpawn(out string reason))
        {
            // Same quiet flip-off as the picture and hammer: saved switch
            // states replay at startup before a room exists.
            SetSwitchOff("Steam Icon");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (steamIconId >= 0)
            return;

        // If we were animating someone else's icon, let go of the local FX
        // hung on it first - from here on this client owns the animation.
        if (steamIconRemoteAdopted)
            ReleaseRemoteSteamIconVisuals();

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger == null || tagger.bodyCollider == null)
        {
            SetSwitchOff("Steam Icon");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your body - try again inside a room.");

            return;
        }

        steamIconId = GTConsole.GetFreeAssetID();
        steamIconOnHand = false;
        steamIconMaterials = null;
        steamIconLight = null;
        steamIconParticles = null;

        // The shared epoch: remotes animate from this too, so the entrance
        // and bob phases line up with the spawner's instead of restarting.
        steamIconStartTime = SteamIconClock;

        Transform anchor = SteamIconAnchor;
        Vector3 spawnPosition = anchor != null
            ? anchor.position + (Vector3.up * 0.1f)
            : tagger.bodyCollider.transform.position + (Vector3.up * 0.35f);

        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, "steamicon", "SteamIcon", steamIconId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, steamIconId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, steamIconId, spawnPosition);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, steamIconId, Quaternion.identity);
        ApplySteamIconMultiplayerAnchor();

        // The anchor commands move the transform; this snapshot carries the
        // knobs (colour, size, sparks, motion, start clock) so the room can
        // animate its copies the same way.
        SendSteamIconState();

        GTConsole.ExecuteCommand("notify", ReceiverGroup.All, "OMALLEYGT Made this Console Assets");

        CoroutineManager.Instance.StartCoroutine(ResendSteamIcon());
    }

    private static void ApplySteamIconMultiplayerAnchor()
    {
        if (steamIconId < 0) return;

        int bindId = steamIconAnchorMode == 1 ? 2 : steamIconAnchorMode == 2 ? 0 : 1;
        Vector3 localOffset = steamIconAnchorMode == 2
            ? new Vector3(0f, 0.35f, 0.5f)
            : new Vector3(0f, 0.28f, 0.12f);

        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, steamIconId, bindId);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, steamIconId, localOffset);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, steamIconId, Quaternion.identity);
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the anchor commands (Console waits ten seconds for the asset), so
    // re-send the grip once everyone has had twelve seconds to catch up.
    private static IEnumerator ResendSteamIcon()
    {
        int id = steamIconId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || steamIconId != id || !Alive(id))
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        ApplySteamIconMultiplayerAnchor();

        // The state snapshot rides along too: whoever missed it at spawn
        // (still downloading, packet drop) catches up here.
        SendSteamIconState();
    }

    public static void DestroySteamIcon()
    {
        if (steamIconId < 0) return;

        int id = steamIconId;
        Material[] materials = steamIconMaterials;
        Light light = steamIconLight;
        ParticleSystem particles = steamIconParticles;
        ParticleSystem sparks = steamIconSparks;
        TrailRenderer trail = steamIconTrail;

        steamIconId = -1;
        steamIconOnHand = false;
        steamIconMaterials = null;
        steamIconLight = null;
        steamIconParticles = null;
        steamIconSparks = null;
        steamIconTrail = null;

        if (steamIconShockwave != null)
        {
            UnityEngine.Object.Destroy(steamIconShockwave);
            steamIconShockwave = null;
            steamIconShockwaveMat = null;
        }

        if (GTConsole.ConsoleAssets.TryGetValue(id, out GTConsole.ConsoleAsset asset) &&
            asset.AssetObject != null &&
            GorillaTagger.Instance != null)
        {
            asset.AssetObject.transform.SetParent(null, true);

            if (particles != null)
            {
                ParticleSystem.EmissionModule emission = particles.emission;
                emission.rateOverTime = 0f;
            }

            if (sparks != null)
            {
                ParticleSystem.EmissionModule sparkEmission = sparks.emission;
                sparkEmission.rateOverTime = 0f;
            }

            if (trail != null)
                trail.emitting = false;

            CoroutineManager.Instance.StartCoroutine(DespawnSteamIconRoutine(asset.AssetObject, id, materials, light));
        }
        else
        {
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, id);
        }
    }

    private static IEnumerator DespawnSteamIconRoutine(GameObject icon, int id, Material[] materials, Light light)
    {
        float elapsed = 0f;
        const float duration = 0.35f;
        Vector3 startScale = icon.transform.localScale;
        Color despawnColor = CurrentSteamIconColor();

        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float t = Mathf.Clamp01(elapsed / duration);
            float glow = 1f - t;

            icon.transform.localScale = startScale * (1f - (t * t));
            icon.transform.Rotate(0f, 540f * Time.deltaTime, 0f, Space.World);

            SetSteamIconEmission(glow, materials, despawnColor);

            if (light != null)
                light.intensity = 2f * glow;

            yield return null;
        }

        SetSteamIconEmission(0f, materials, despawnColor);

        if (light != null)
            light.intensity = 0f;

        GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, id);

        if (icon != null)
            UnityEngine.Object.Destroy(icon);
    }

    // The knobs behind the incremental buttons. Every turn re-broadcasts the
    // state snapshot (one small event), so the room's copy of the icon
    // changes anchor, motion, colour, size and sparks together with yours.
    public static void SteamIconAnchorNext(bool increment)
    {
        steamIconAnchorMode = Next(steamIconAnchorMode, 3, increment);

        if (steamIconId >= 0)
            ApplySteamIconMultiplayerAnchor();

        SendSteamIconState();
    }

    public static void SteamIconMoveNext(bool increment)
    {
        steamIconMode = Next(steamIconMode, 3, increment);
        SendSteamIconState();
    }

    public static void SteamIconColorNext(bool increment)
    {
        steamIconColorTheme = Next(steamIconColorTheme, 6, increment);
        SendSteamIconState();
    }

    public static void SteamIconSizeNext(bool increment)
    {
        steamIconSizeMode = Next(steamIconSizeMode, steamIconSizeScales.Length, increment);
        SendSteamIconState();
    }

    // Wraps either way round: left on the bump goes back a step.
    private static int Next(int value, int length, bool increment) =>
            (value + (increment ? 1 : -1) + length) % length;

    public static void SteamIconSparksOn()
    {
        steamIconSparksOn = true;
        SendSteamIconState();
    }

    public static void SteamIconSparksOff()
    {
        steamIconSparksOn = false;
        SendSteamIconState();
    }

    public static string SteamAnchorDisplay()
    {
        string[] names = { "Left Hand", "Right Hand", "Head", };

        return $"Steam Anchor: {names[steamIconAnchorMode]}";
    }

    public static string SteamMoveDisplay()
    {
        string[] names = { "Follow", "Orbit", "Stay", };

        return $"Steam Move: {names[steamIconMode]}";
    }

    public static string SteamColorDisplay()
    {
        string[] names = { "Blue", "Rainbow", "Green", "Red", "Gold", "Purple", };

        return $"Steam Color: {names[steamIconColorTheme]}";
    }

    public static string SteamSizeDisplay()
    {
        string[] names = { "Small", "Medium", "Large", "XL", };

        return $"Steam Size: {names[steamIconSizeMode]}";
    }

    public static string SteamSparksDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Steam Sparks");

        return
                $"Steam Sparks: {(button != null && button.enabled
                                                ? "<color=green>ON</color>"
                                                : "<color=red>OFF</color>")}";
    }

    // Called every frame from Console.Update. The client that pressed the
    // button animates its own icon from the plain statics; every other
    // client re-runs the very same animation on the room's copy, driven by
    // the state snapshot that arrived over the network and bound to the
    // spawner's rig - so the whole room sees the bob, orbit, glow and
    // sparks without a single per-frame packet.
    public static void UpdateSteamIcon()
    {
        if (steamIconId >= 0)
            UpdateOwnedSteamIcon();
        else
            UpdateRemoteSteamIcon();
    }

    private static void UpdateOwnedSteamIcon()
    {
        if (!GTConsole.ConsoleAssets.TryGetValue(steamIconId, out GTConsole.ConsoleAsset asset) ||
            asset.AssetObject == null)
            return;

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger == null || tagger.headCollider == null)
            return;

        Transform anchor = SteamIconAnchor;

        if (anchor == null)
            return;

        steamIconActiveColorTheme = steamIconColorTheme;

        if (!steamIconOnHand)
            AdoptSteamIcon(asset, anchor, true);

        // Fetched after adoption: the spawner starts the shared entrance
        // clock while adopting, and this copy has to carry that epoch.
        AnimateSteamIcon(asset, OwnerSteamIconState(), anchor, tagger.headCollider.transform);
    }

    private static void UpdateRemoteSteamIcon()
    {
        if (steamIconRemoteId < 0) return;

        if (!steamIconStates.TryGetValue(steamIconRemoteId, out SteamIconState state))
            return;

        if (!GTConsole.ConsoleAssets.TryGetValue(steamIconRemoteId, out GTConsole.ConsoleAsset asset) ||
            asset.AssetObject == null)
        {
            // The room's copy is gone (or still downloading): take down any
            // local FX we hung on it and wait instead of animating nothing.
            if (steamIconRemoteAdopted)
                ReleaseRemoteSteamIconVisuals();

            return;
        }

        // The asset is bound to the spawner's rig by the networked anchor
        // command - follow that rig, never your own.
        VRRig ownerRig = GTConsole.GetVRRigFromActor(asset.BindPlayerActor);

        if (ownerRig == null)
            return;

        Transform head = RemoteSteamIconHead(ownerRig);
        Transform anchor = RemoteSteamIconAnchor(ownerRig, state.AnchorMode, head);

        if (anchor == null || head == null)
            return;

        steamIconActiveColorTheme = state.ColorTheme;

        if (!steamIconOnHand)
            AdoptSteamIcon(asset, anchor, false);

        AnimateSteamIcon(asset, state, anchor, head);
    }

    // The moment the asset is on screen: pin it to the anchor, give it the
    // local glow materials and FX, and start the animation phase. The
    // spawner also restarts the shared entrance clock here and broadcasts
    // it, so the room plays the entrance from the same instant the icon
    // became visible to the person who spawned it.
    private static void AdoptSteamIcon(GTConsole.ConsoleAsset asset, Transform anchor, bool owner)
    {
        Transform icon = asset.AssetObject.transform;

        steamIconWorldSize = icon.lossyScale;
        icon.SetParent(anchor, false);

        FixSteamIconMaterial(asset.AssetObject);
        CreateSteamIconFX(asset.AssetObject);
        CreateSteamIconShockwave(icon.position);

        steamIconOnHand = true;
        steamIconHasSmoothPos = false;
        steamIconSpin = 0f;
        steamIconSpinBoost = 0f;
        steamIconFreePos = icon.position;

        if (owner)
        {
            steamIconStartTime = SteamIconClock;
            SendSteamIconState();
        }
        else
        {
            steamIconRemoteAdopted = true;
        }
    }

    // Where the spawner's icon hangs on the spawner's rig: hands, or the
    // head for the head anchor - the mirror of SteamIconAnchor above.
    private static Transform RemoteSteamIconAnchor(VRRig rig, int anchorMode, Transform head)
    {
        switch (anchorMode)
        {
            case 1:  return rig.rightHandTransform;
            case 2:  return head;
            default: return rig.leftHandTransform;
        }
    }

    private static Transform RemoteSteamIconHead(VRRig rig)
    {
        if (rig == null) return null;

        if (rig.headMesh != null)
            return rig.headMesh.transform;

        return rig.head != null && rig.head.rigTarget != null ? rig.head.rigTarget.transform : null;
    }

    // The shared animation itself - one body for the spawner and every
    // spectator alike. Phases run on time elapsed from the networked start
    // clock (computed in double, so float precision at Photon's TickCount
    // based time never steps the bob), which is what keeps two clients
    // holding the same state drawing the same pose.
    private static void AnimateSteamIcon(GTConsole.ConsoleAsset asset, SteamIconState state, Transform anchor,
            Transform head)
    {
        Transform icon = asset.AssetObject.transform;

        if (icon.parent != anchor)
            icon.SetParent(anchor, false);

        float elapsed = SteamIconElapsed(state.StartTime);
        steamIconElapsed = elapsed;

        float t = Mathf.Clamp01(elapsed / 0.6f);
        float elastic = ElasticOut(t);
        float breathe = t >= 1f ? 1f + (0.04f * Mathf.Sin(elapsed * 2.5f)) : 1f;

        float bob = Mathf.Sin(elapsed * 2f);
        bool headMode = state.AnchorMode == 2;
        Vector3 headForward = head.forward;

        float upOffset = headMode ? 0.35f + (bob * 0.02f) : 0.28f + (bob * 0.03f);
        float forwardOffset = headMode ? steamIconFollowDist * 4f : steamIconFollowDist;

        Vector3 targetPosition;

        switch (state.MoveMode)
        {
            case 1:
                float orbitAngle = elapsed * 1.6f;
                Vector3 orbitCenter = head.position;
                targetPosition = orbitCenter
                    + new Vector3(Mathf.Cos(orbitAngle) * 0.55f, 0.25f + (bob * 0.05f), Mathf.Sin(orbitAngle) * 0.55f);
                break;
            case 2:
                targetPosition = steamIconFreePos + (Vector3.up * (bob * 0.05f));
                break;
            default:
                targetPosition = anchor.position
                    + (Vector3.up * upOffset)
                    + (headForward * forwardOffset);
                break;
        }

        targetPosition -= Vector3.up * (0.15f * (1f - EaseOutCubic(t)));

        if (!steamIconHasSmoothPos)
        {
            steamIconSmoothPos = targetPosition;
            steamIconHasSmoothPos = true;
        }

        Vector3 previousSmooth = steamIconSmoothPos;
        steamIconSmoothPos = Vector3.Lerp(steamIconSmoothPos, targetPosition, 1f - Mathf.Exp(-12f * Time.deltaTime));

        Vector3 followVelocity = (steamIconSmoothPos - previousSmooth) / Mathf.Max(Time.deltaTime, 0.0001f);
        float followSpeed = followVelocity.magnitude;

        icon.position = steamIconSmoothPos;

        steamIconSpinBoost = Mathf.Lerp(steamIconSpinBoost, Mathf.Clamp(followSpeed * 8f, 0f, 500f), Time.deltaTime * 4f);
        steamIconSpin += steamIconSpinBoost * Time.deltaTime;

        // The base spin runs off the shared clock (wrapped so hours of play
        // never eat float precision); the follow boost is a local flourish
        // layered on top of it.
        float spin = ((elapsed * steamIconSpinSpeed) % 360f) + steamIconSpin;

        Quaternion baseRotation = Quaternion.Euler(bob * 8f, spin, Mathf.Sin(elapsed * 1.6f) * 6f);

        if (followSpeed > 0.4f)
        {
            Vector3 leanAxis = Vector3.Cross(Vector3.up, followVelocity / followSpeed);
            if (leanAxis.sqrMagnitude > 0.001f)
                baseRotation = Quaternion.AngleAxis(Mathf.Clamp(followSpeed * 10f, 0f, 45f), leanAxis.normalized) * baseRotation;
        }

        icon.rotation = baseRotation;

        Vector3 parentScale = anchor.lossyScale;
        Vector3 targetWorld = steamIconWorldSize * (elastic * breathe * steamIconSizeScales[state.SizeMode]);
        icon.localScale = new Vector3(
            targetWorld.x / SafeScale(parentScale.x),
            targetWorld.y / SafeScale(parentScale.y),
            targetWorld.z / SafeScale(parentScale.z));

        Color themeColor = CurrentSteamIconColor();
        float flare = 1f + Mathf.Clamp(followSpeed * 0.25f, 0f, 1.5f);
        float pulse = (0.75f + (0.45f * Mathf.Sin(elapsed * 3f))) * t * flare * steamIconGlowMult;
        SetSteamIconEmission(pulse, steamIconMaterials, themeColor);

        if (steamIconLight != null)
        {
            steamIconLight.color = themeColor;
            steamIconLight.intensity = ((1.2f + (0.8f * Mathf.Sin(elapsed * 3f))) * t) * flare * steamIconGlowMult;
        }

        if (steamIconParticles != null)
        {
            ParticleSystem.MainModule particleMain = steamIconParticles.main;
            particleMain.startColor = new Color(themeColor.r, themeColor.g, themeColor.b, 0.45f);

            ParticleSystem.EmissionModule emission = steamIconParticles.emission;
            emission.rateOverTime = 22f * t * steamIconParticleMult;
        }

        if (steamIconSparks != null)
        {
            ParticleSystem.MainModule sparkMain = steamIconSparks.main;
            sparkMain.startColor = new Color(themeColor.r * 1.4f, themeColor.g * 1.4f, themeColor.b * 1.4f, 0.9f);

            ParticleSystem.EmissionModule sparkEmission = steamIconSparks.emission;
            sparkEmission.rateOverTime = state.Sparks ? (8f + (followSpeed * 40f)) * t * steamIconParticleMult : 0f;
        }

        if (steamIconTrail != null)
            steamIconTrail.emitting = state.Sparks && t >= 1f;

        UpdateSteamIconShockwave();
    }

    // Let go of the local FX hung on a room-owned icon without touching the
    // asset itself - it belongs to whoever spawned it.
    private static void ReleaseRemoteSteamIconVisuals()
    {
        if (steamIconShockwave != null)
        {
            UnityEngine.Object.Destroy(steamIconShockwave);
            steamIconShockwave    = null;
            steamIconShockwaveMat = null;
        }

        if (steamIconLight != null)
            UnityEngine.Object.Destroy(steamIconLight.gameObject);

        if (steamIconParticles != null)
            UnityEngine.Object.Destroy(steamIconParticles.gameObject);

        if (steamIconSparks != null)
            UnityEngine.Object.Destroy(steamIconSparks.gameObject);

        if (steamIconTrail != null)
            UnityEngine.Object.Destroy(steamIconTrail);

        steamIconMaterials     = null;
        steamIconLight         = null;
        steamIconParticles     = null;
        steamIconSparks        = null;
        steamIconTrail         = null;
        steamIconOnHand        = false;
        steamIconHasSmoothPos  = false;
        steamIconRemoteAdopted = false;
    }

    private static Color CurrentSteamIconColor()
    {
        switch (steamIconActiveColorTheme)
        {
            case 1: return Color.HSVToRGB(Mathf.Repeat(steamIconElapsed * 0.15f, 1f), 0.65f, 1.2f);
            case 2: return new Color(0.2f, 1.2f, 0.5f);
            case 3: return new Color(1.3f, 0.25f, 0.3f);
            case 4: return new Color(1.3f, 0.95f, 0.3f);
            case 5: return new Color(1.2f, 0.35f, 1.1f);
            default: return new Color(0.45f, 0.75f, 1.1f);
        }
    }

    private static float ElasticOut(float t)
    {
        if (t <= 0f) return 0f;
        if (t >= 1f) return 1f;

        return (Mathf.Pow(2f, -10f * t) * Mathf.Sin((t * 10f - 0.75f) * (2f * Mathf.PI / 3f))) + 1f;
    }

    private static float EaseOutCubic(float t)
    {
        return 1f - Mathf.Pow(1f - t, 3f);
    }

    private static float SafeScale(float scale)
    {
        return Mathf.Abs(scale) < 0.0001f ? 1f : scale;
    }

    private static void SetSteamIconEmission(float intensity, Material[] materials, Color glow)
    {
        if (materials == null) return;

        Color emission = glow * intensity;

        foreach (Material material in materials)
        {
            if (material != null)
                material.SetColor("_EmissionColor", emission);
        }
    }

    private static void FixSteamIconMaterial(GameObject iconObject)
    {
        Shader shader =
            Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Universal Render Pipeline/Lit")
            ?? Shader.Find("Sprites/Default")
            ?? Shader.Find("Standard");

        if (shader == null)
            return;

        List<Material> materials = new List<Material>();

        foreach (Renderer renderer in iconObject.GetComponentsInChildren<Renderer>(true))
        {
            Material source = renderer.sharedMaterial;
            if (source == null) continue;

            Material replacement = new Material(shader);

            if (source.mainTexture != null)
            {
                replacement.mainTexture = source.mainTexture;
                replacement.SetTexture("_BaseMap", source.mainTexture);
            }

            replacement.color = Color.white;
            replacement.SetColor("_BaseColor", Color.white);
            replacement.EnableKeyword("_EMISSION");
            replacement.SetColor("_EmissionColor", CurrentSteamIconColor());
            replacement.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;

            SetFxMaterial(renderer, replacement);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            materials.Add(replacement);
        }

        steamIconMaterials = materials.ToArray();
    }

    private static void CreateSteamIconFX(GameObject iconObject)
    {
        GameObject lightObject = new GameObject("SteamIconLight");
        lightObject.transform.SetParent(iconObject.transform, false);

        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.45f, 0.7f, 1f);
        light.range = 2.4f;
        light.intensity = 0f;
        light.shadows = LightShadows.None;

        steamIconLight = light;

        GameObject particleObject = new GameObject("SteamIconSteam");
        particleObject.transform.SetParent(iconObject.transform, false);

        ParticleSystem particles = particleObject.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = particles.main;
        main.loop = true;
        main.playOnAwake = true;
        main.startLifetime = 1.2f;
        main.startSpeed = 0.3f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.11f);
        main.startColor = new Color(0.55f, 0.8f, 1f, 0.45f);
        main.maxParticles = 100;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = -0.02f;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.14f;

        ParticleSystem.VelocityOverLifetimeModule velocity = particles.velocityOverLifetime;
        velocity.enabled = true;
        velocity.space = ParticleSystemSimulationSpace.World;
        velocity.x = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);
        velocity.y = new ParticleSystem.MinMaxCurve(0.2f, 0.45f);
        velocity.z = new ParticleSystem.MinMaxCurve(-0.04f, 0.04f);

        ParticleSystem.SizeOverLifetimeModule size = particles.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.4f));

        ParticleSystem.ColorOverLifetimeModule colorOverLife = particles.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0.3f, 0.5f), new GradientAlphaKey(0f, 1f) });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer particleRenderer = particleObject.GetComponent<ParticleSystemRenderer>();

        Shader particleShader =
            Shader.Find("Universal Render Pipeline/Particles/Unlit")
            ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
            ?? Shader.Find("Particles/Standard Unlit")
            ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
            ?? Shader.Find("Sprites/Default");

        if (particleShader != null)
        {
            Material particleMaterial = new Material(particleShader);
            particleMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(particleRenderer, particleMaterial);
        }

        particleRenderer.renderMode = ParticleSystemRenderMode.Billboard;

        steamIconParticles = particles;

        GameObject sparkObject = new GameObject("SteamIconSparks");
        sparkObject.transform.SetParent(iconObject.transform, false);

        ParticleSystem sparks = sparkObject.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule sparkMainModule = sparks.main;
        sparkMainModule.loop = true;
        sparkMainModule.playOnAwake = true;
        sparkMainModule.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
        sparkMainModule.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.4f);
        sparkMainModule.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.035f);
        sparkMainModule.maxParticles = 120;
        sparkMainModule.simulationSpace = ParticleSystemSimulationSpace.World;
        sparkMainModule.gravityModifier = 0.25f;
        sparkMainModule.scalingMode = ParticleSystemScalingMode.Hierarchy;

        ParticleSystem.EmissionModule sparkEmission = sparks.emission;
        sparkEmission.rateOverTime = 0f;

        ParticleSystem.ShapeModule sparkShape = sparks.shape;
        sparkShape.shapeType = ParticleSystemShapeType.Sphere;
        sparkShape.radius = 0.1f;

        ParticleSystem.SizeOverLifetimeModule sparkSize = sparks.sizeOverLifetime;
        sparkSize.enabled = true;
        sparkSize.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 1f, 1f, 0.2f));

        ParticleSystem.ColorOverLifetimeModule sparkColorOverLife = sparks.colorOverLifetime;
        sparkColorOverLife.enabled = true;
        sparkColorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer sparkRenderer = sparkObject.GetComponent<ParticleSystemRenderer>();

        if (particleShader != null)
        {
            Material sparkMaterial = new Material(particleShader);
            sparkMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(sparkRenderer, sparkMaterial);
        }

        sparkRenderer.renderMode = ParticleSystemRenderMode.Billboard;

        steamIconSparks = sparks;

        TrailRenderer trail = iconObject.AddComponent<TrailRenderer>();
        trail.time = 0.35f;
        trail.minVertexDistance = 0.025f;
        trail.widthCurve = AnimationCurve.EaseInOut(0f, 0.14f, 1f, 0f);
        trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows = false;
        trail.emitting = false;

        if (particleShader != null)
        {
            Material trailMaterial = new Material(particleShader);
            trailMaterial.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(trail, trailMaterial);
        }

        ApplySteamIconTrailColor(trail, CurrentSteamIconColor());

        steamIconTrail = trail;
    }

    private static void ApplySteamIconTrailColor(TrailRenderer trail, Color color)
    {
        Gradient gradient = new Gradient();
        gradient.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            new[] { new GradientAlphaKey(0.65f, 0f), new GradientAlphaKey(0f, 1f) });

        trail.colorGradient = gradient;
    }

    private static void CreateSteamIconShockwave(Vector3 position)
    {
        if (steamIconShockwave == null)
        {
            steamIconShockwave = GameObject.CreatePrimitive(PrimitiveType.Quad);

            Collider collider = steamIconShockwave.GetComponent<Collider>();
            if (collider != null)
                UnityEngine.Object.Destroy(collider);

            Shader shader =
                Shader.Find("Universal Render Pipeline/Unlit")
                ?? Shader.Find("Sprites/Default")
                ?? Shader.Find("Standard");

            if (shader != null)
            {
                steamIconShockwaveMat = new Material(shader);
                steamIconShockwaveMat.mainTexture = GetShockwaveTexture();
                SetFxMaterial(steamIconShockwave.GetComponent<Renderer>(), steamIconShockwaveMat);
            }

            steamIconShockwave.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            steamIconShockwave.GetComponent<Renderer>().receiveShadows = false;
        }

        steamIconShockwavePos = position;
        steamIconShockwave.transform.position = position;
        steamIconShockwave.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        steamIconShockwave.transform.localScale = Vector3.one * 0.3f;
        steamIconShockwaveT = 0f;
    }

    private static void UpdateSteamIconShockwave()
    {
        if (steamIconShockwave == null || steamIconShockwaveT >= 0.6f)
            return;

        steamIconShockwaveT += Time.deltaTime;

        float p = Mathf.Clamp01(steamIconShockwaveT / 0.6f);
        float alpha = (1f - p) * (1f - p) * 0.8f;

        steamIconShockwave.transform.localScale = Vector3.one * (0.3f + (p * 2.4f));

        if (steamIconShockwaveMat != null)
        {
            Color color = CurrentSteamIconColor();
            steamIconShockwaveMat.SetColor("_BaseColor", new Color(color.r, color.g, color.b, alpha));
            steamIconShockwaveMat.color = new Color(color.r, color.g, color.b, alpha);
        }

        if (steamIconShockwaveT >= 0.6f)
        {
            UnityEngine.Object.Destroy(steamIconShockwave);
            steamIconShockwave = null;
            steamIconShockwaveMat = null;
        }
    }

    private static Texture2D GetShockwaveTexture()
    {
        if (shockwaveTexture != null)
            return shockwaveTexture;

        const int size = 128;
        shockwaveTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        shockwaveTexture.wrapMode = TextureWrapMode.Clamp;

        float center = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Mathf.Sqrt(((x - center) * (x - center)) + ((y - center) * (y - center))) / center;
                float band = Mathf.Clamp01(1f - (Mathf.Abs(distance - 0.75f) / 0.25f));
                float alpha = band * band;

                shockwaveTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        shockwaveTexture.Apply();

        return shockwaveTexture;
    }

    private static Texture2D GetSteamParticleTexture()
    {
        if (steamParticleTexture != null)
            return steamParticleTexture;

        const int size = 64;
        steamParticleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        steamParticleTexture.wrapMode = TextureWrapMode.Clamp;

        float center = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Mathf.Sqrt(((x - center) * (x - center)) + ((y - center) * (y - center))) / center;
                float alpha = Mathf.Clamp01(1f - distance);
                alpha *= alpha;

                steamParticleTexture.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }

        steamParticleTexture.Apply();

        return steamParticleTexture;
    }

    // ---------------------------------------------------------------------
    // Jurassic Logo: the Jurassic World logo from this menu's asset bundle
    // template project (Logo_joind), fitted to 1.4 m by the bundle build
    // itself and anchored to your left hand like the hammer, with the song
    // baked in as a looping AudioSource that plays on awake. The rig
    // inside the asset carries an Animator that plays its own entrance
    // (scale pop with a -140 degree spin-in) and then floats and turns
    // forever - every client runs that Animator locally from its own
    // instantiate, so no animation frames ever cross the wire.
    // ---------------------------------------------------------------------

    private const string LogoBundle = "logo_joind";
    private const string LogoAsset  = "JurassicLogo";
    private const string LogoSound  = "Song";
    private const string LogoClip   = "jp_logo_song";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    // The logo hangs off the left hand like the hammer does.
    private const int LogoAnchor = 1;

    // The bundle bakes the logo 1.4 m wide. At arm's length that is far
    // wider than two eyes can fuse: each eye lands on a different part of
    // it, so it only reads with one eye shut and doubles up with two. The
    // root scale cuts it to 0.5 m, and the pose lifts it clear of the panel
    // and out past the hand to roughly 0.7 m from the face, where both eyes
    // land on the same picture. Axes follow the hand rig the menu uses:
    // -X runs away from your face, +Z is up, +Y is left.
    private static readonly Vector3 LogoLocalPose = new(-0.3f, 0f, 0.45f);
    private static readonly Vector3 LogoRootScale = new(0.357f, 0.357f, 0.357f);

    private static int logoAssetId = -1;

    public static string JpLogoDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Jurassic Logo");

        return
                $"Jurassic Logo: {(button != null && button.enabled
                                        ? "<color=green>ON</color>"
                                        : "<color=red>OFF</color>")}";
    }

    public static void SpawnJpLogo()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Jurassic Logo");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (logoAssetId >= 0)
            return;

        logoAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). The anchor lands the
        // logo on your left hand - BindObject's slot 1 - and the pose then
        // parks it above and past the hand at a size the eyes can fuse; the
        // baked animator floats and turns it around that point. The song's
        // AudioSource plays on awake inside the bundle, so every client
        // hears it the moment their copy exists, with the playsound command
        // as a backstop for anyone the first pass missed.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, LogoBundle, LogoAsset, logoAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, logoAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, logoAssetId, LogoAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, logoAssetId, LogoLocalPose);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, logoAssetId,
                Quaternion.identity);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, logoAssetId, LogoRootScale);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, logoAssetId, LogoSound, LogoClip);

        NotifiLib.SendNotification("Jurassic logo on your hand.");

        CoroutineManager.Instance.StartCoroutine(ResendJpLogo());
    }

    public static void RemoveJpLogo()
    {
        DestroyAsset(logoAssetId);

        logoAssetId = -1;
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-ups (Console waits ten seconds per asset), so re-send
    // everything once everyone has had twelve seconds to catch up. The
    // anchor goes first: BindObject re-parents, so the pose and scale must
    // land after it rather than be re-parented away (same order as the
    // hammer).
    // PlayAudioSource skips a source that is already playing, so the song
    // does not restart on this pass.
    private static IEnumerator ResendJpLogo()
    {
        yield return new WaitForSeconds(12f);

        if (!Alive(logoAssetId))
            yield break;

        int id = logoAssetId;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, LogoAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, id, LogoLocalPose);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, id, Quaternion.identity);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, LogoRootScale);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, id, LogoSound, LogoClip);
    }

    // ---------------------------------------------------------------------
    // 2026 Peak: the portrait screen that streams media/peak2026.mp4
    // straight off raw.githubusercontent (the same proven path as park.mp4
    // - no redirect hop and Range answered, which is what Unity's
    // VideoPlayer streams best), sixteen poster cards orbiting the frame,
    // the peak logo floating above and behind the ring, and a slow fade
    // out when the switch goes off. Built by Assets/Build Peak Bundle in
    // the 6000.2.9f1 bundle project and committed to this repo under
    // bundles/peak2026 (ServerData has no room for it, so Console falls
    // back to RiftixAssetsURL). All the motion lives in Console.PeakAnimate
    // on every client - pure functions of time, nothing on the wire - and
    // the fade here only raises the flag that coroutine watches: the
    // asset-destroy goes out when the fade has finished, so the room sees
    // the whole fade rather than a pop.
    // ---------------------------------------------------------------------

    private const string PeakBundle       = "peak2026";
    private const string PeakAsset        = "PeakRiftix";

    // Path from the instantiated root down to the screen: the builder
    // hangs Screen under Stage (root > Stage > Screen), and Transform.Find
    // on a plain name only matches DIRECT children - "Screen" alone threw
    // a NullReferenceException in SetVideoURL, so the url never landed and
    // the screen sat on its poster with no video and no song.
    private const string PeakScreenChild  = "Stage/Screen";

    // The song and video in one file, encoded as peak2026.mp4 in this
    // menu's public repo: HE-AACv2 stereo under an h264 portrait picture,
    // played through the screen's Direct-mode audio so no AudioSource
    // hangs off the quad.
    private const string PeakVideoUrl =
            "https://raw.githubusercontent.com/OMalley1112/RIFTIX-Menu/main/media/peak2026.mp4";

    // Built at real size (0.96 x 1.44 m screen, 1 m card ring), so the
    // spawn only has to place it - scale stays one.
    private static readonly Vector3 PeakScale = new(1f, 1f, 1f);

    // The live copy (switch ON) and, separately, the copy waiting out its
    // fade (switch OFF): a press during the fade has to take the old one
    // down at once rather than let two peaks share the frame.
    private static int peakAssetId = -1;
    private static int peakOldId   = -1;

    // Raised by RemovePeak and watched by Console.PeakAnimate, which runs
    // on every client - this static is only ever set on the client that
    // pressed the button, so only that copy fades.
    public static bool PeakFadeRequested;

    public static string PeakDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("2026 Peak");

        return
                $"2026 Peak: {(button != null && button.enabled
                                    ? "<color=green>ON</color>"
                                    : "<color=red>OFF</color>")}";
    }

    public static void SpawnPeak()
    {
        // Re-entry guard like the scythe, sword and cat spawns: a
        // double-call would overwrite peakAssetId and leak the first
        // screen with nobody holding its id.
        if (peakAssetId >= 0)
            return;

        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("2026 Peak");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        // A copy still fading out: take it down at once. Its id cannot
        // collide with the new one, because the old object is still
        // alive and GetFreeAssetID will not hand its id back.
        if (PeakFadeRequested && peakOldId >= 0 && Alive(peakOldId))
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, peakOldId);

        peakOldId         = -1;
        PeakFadeRequested = false;

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("2026 Peak");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        // Same pose as the TikTok picture: SpawnDistance metres ahead of
        // you at eye height, turned to face you (see SpawnPicture for why
        // plain LookRotation back at your head is the whole orientation).
        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        Vector3 position = head.position + forward * SpawnDistance;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        peakAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds), so the screen is in
        // place before the video command lands on it.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, PeakBundle, PeakAsset, peakAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, peakAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, peakAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, peakAssetId, PeakScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, peakAssetId, PeakScreenChild,
                PeakVideoUrl);

        NotifiLib.SendNotification("2026 Peak is up.");

        CoroutineManager.Instance.StartCoroutine(ResendPeak());
    }

    public static void RemovePeak()
    {
        int id = peakAssetId;

        peakAssetId = -1;

        if (id < 0)
            return;

        if (!Alive(id))
        {
            // Still downloading: Console's destroy handler waits out the
            // load and takes the screen down the moment it lands - the
            // old early return orphaned a peak that arrived a second
            // later with nobody holding its id.
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, id);

            return;
        }

        // Hand the copy to Console.PeakAnimate: its loop sees the flag,
        // fades every renderer out through _BaseColor alpha over a couple
        // of seconds and only then sends asset-destroy.
        peakOldId         = id;
        PeakFadeRequested = true;
    }

    // Called by Console.PeakAnimate once the fade has run (or the copy
    // was torn down early): forget the fading id and lower the flag so
    // the next spawn starts clean.
    public static void PeakFadeDone(int assetId)
    {
        if (peakOldId == assetId)
            peakOldId = -1;

        PeakFadeRequested = false;
    }

    // Anyone still downloading the bundle when the spawn went out would
    // drop the follow-ups (Console waits ten seconds per asset), so
    // re-send everything once everyone has had twelve seconds to catch
    // up. SetVideoURL skips a clip that is already playing, so the song
    // does not restart on this pass.
    private static IEnumerator ResendPeak()
    {
        yield return new WaitForSeconds(12f);

        if (!Alive(peakAssetId))
            yield break;

        Transform peak = GTConsole.ConsoleAssets[peakAssetId].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, peakAssetId, peak.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, peakAssetId, peak.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, peakAssetId, PeakScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, peakAssetId, PeakScreenChild,
                PeakVideoUrl);
    }

    // ---------------------------------------------------------------------
    // Cats: the two lowpoly cats from the asset template project - one
    // spinning on your left hand, one spinning on your head - with the
    // song baked into the head cat's looping AudioSource. Built by
    // Assets/Build Cats Bundle in the 2022.3.2f1 bundle project and
    // committed to this repo under bundles/riftix_cats (ServerData has no
    // room for it, so Console falls back to RiftixAssetsURL). The spin is
    // a baked yaw Animator on each cat's Spin child, so every client turns
    // its own copy from its own instantiate with no frames on the wire,
    // and the pose is fitted in world space (the trick FitCowboyHat uses
    // for the hat) so placement never depends on which way an anchor's
    // local axes happen to point.
    // ---------------------------------------------------------------------

    private const string CatsBundle   = "riftix_cats";
    private const string CatHandAsset = "CatHandRiftix";
    private const string CatHeadAsset = "CatHeadRiftix";
    private const string CatsSound    = "Song";
    private const string CatsClip     = "catsong";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int CatHandAnchor = 1;
    private const int CatHeadAnchor = 0;

    // The cats used to sit at full bundle size right by your face: 0.26 m
    // of cat at menu-reading distance is wider than two eyes can fuse, so
    // it only read with one eye shut and doubled up with two - the exact
    // problem the Jurassic logo had. Same cure: shrink both cats and push
    // the hand cat out past the hand (horizontally away from your head),
    // to roughly 0.6 m from the face where both eyes land on the same
    // cat. The scale rides SendCat and the resend; the push is baked into
    // the world-space fit, so it survives re-anchoring.
    private const float CatHandScale = 0.7f;
    private const float CatHeadScale = 0.65f;
    private const float CatHandPush  = 0.22f;

    private static int catHandAssetId = -1;
    private static int catHeadAssetId = -1;

    // Bumped by every new piece-spawn run, by RemoveCats and by the
    // room reset: a run that wakes up to a newer generation stands down
    // instead of racing it (see SpawnCatsPieces).
    private static int catsSpawnEpoch;

    public static string CatsDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Cats");

        return
                $"Cats: {(button != null && button.enabled
                                  ? "<color=green>ON</color>"
                                  : "<color=red>OFF</color>")}";
    }

    public static void SpawnCats()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Cats");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (catHandAssetId >= 0)
            return;

        catHandAssetId = GTConsole.GetFreeAssetID();
        catHeadAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). Hand cat on your left
        // hand, head cat on your crown; colliders out (hands must not climb
        // their own cats). The zero pose is only a placeholder - FitCats
        // lands both in world space once they exist. The head cat carries
        // the song: baked AudioSource playing on awake, with asset-playsound
        // as the backstop for anyone the first pass missed.
        //
        // Both cats share one bundle, so they go out in turn: firing the two
        // asset-spawns at once makes Console download the same bytes twice
        // and LoadFromMemory the second copy is rejected ("another
        // AssetBundle with the same files is already loaded"), which can
        // drop a piece on the floor of the race. The head cat starts only
        // once the hand cat has instantiated - by then the bundle sits in
        // the pool and the second spawn reuses it.
        CoroutineManager.Instance.StartCoroutine(SpawnCatsPieces());

        NotifiLib.SendNotification("Cats on.");

        CoroutineManager.Instance.StartCoroutine(ResendCats());
        CoroutineManager.Instance.StartCoroutine(FitCats());
    }

    // Hand cat first, then the head cat (and its song) the moment the first
    // has come up. Ten seconds is Console's own wait: if the hand never
    // appears the head still gets its turn instead of hanging behind it.
    private static IEnumerator SpawnCatsPieces()
    {
        // Capture the generation and BOTH ids up front: a toggle off/on
        // during the ten-second wait used to leave this stale run racing
        // the fresh one - double-spawning the head cat, or this run's
        // failure branch killing the new attempt's switch and ids with
        // a bogus "failed to download" toast.
        int epoch  = ++catsSpawnEpoch;
        int handId = catHandAssetId;
        int headId = catHeadAssetId;

        SendCat(CatHandAsset, handId, CatHandAnchor, CatHandScale);

        float giveUp = Time.time + 10f;

        while (!Alive(handId) && Time.time < giveUp)
            yield return null;

        // Somebody toggled us off, respawned us, or left the room while
        // we waited: the ids and the switch belong to a newer owner now.
        if (epoch != catsSpawnEpoch)
            yield break;

        if (!Alive(handId))
        {
            // The bundle never arrived (host unreachable, or the file not
            // published yet). Clear the ids and flip the switch so the next
            // press is a clean retry: otherwise the allocated id makes
            // SpawnCats return early and the button sits ON doing nothing.
            catHandAssetId = -1;
            catHeadAssetId = -1;
            SetSwitchOff("Cats");

            NotifiLib.SendNotification("Cats failed to download - press again.");

            yield break;
        }

        SendCat(CatHeadAsset, headId, CatHeadAnchor, CatHeadScale);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, headId, CatsSound,
                CatsClip);
    }

    // The full spawn/anchor/pose run for one cat: spawn, colliders out,
    // anchor, then the placeholder zero pose - anchor before pose because
    // BindObject re-parents and would carry the pose away with it. The
    // root scale goes out last so the fit's lift (measured in the model's
    // own units) still lands the shrunken cat on palm or crown.
    private static void SendCat(string assetName, int assetId, int anchorSlot, float scale)
    {
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, CatsBundle, assetName, assetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, assetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, assetId, anchorSlot,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, assetId, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, assetId,
                Quaternion.identity);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, assetId,
                Vector3.one * scale);
    }

    // Where each cat sits, in world space: the hand cat a little over the
    // palm (its origin is its own centre, so the lift puts its belly on
    // the hand), the head cat centred on the crown exactly the way the
    // cowboy hat is fitted - both turned to face where you face. The local
    // values are derived from the anchor's own transform, so the pose
    // lands the same whichever way the anchor's axes point.
    private static IEnumerator FitCats()
    {
        // Each cat is fitted the moment its own copy exists: one piece
        // failing to download must not leave the other sitting at its
        // anchor's origin - the head anchor would park a cat inside your
        // head, where you cannot see it at all.
        yield return FitOneCatWhenReady(catHandAssetId, true);
        yield return FitOneCatWhenReady(catHeadAssetId, false);
    }

    // Wait for one cat to exist, then place it. onHand picks the palm lift
    // (hand cat) or the crown fit (head cat).
    private static IEnumerator FitOneCatWhenReady(int assetId, bool onHand)
    {
        if (assetId < 0)
            yield break;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId))
            yield break;

        // Let the anchor commands land first: the pose commands below go
        // out after them and Console runs commands in order.
        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null)
            yield break;

        Transform head = localRig.headMesh.transform;
        Transform hand = localRig.leftHandTransform.parent;

        // Top of the head's renderer bounds, the way the hat finds it.
        Renderer headRenderer = localRig.headMesh.GetComponentInChildren<Renderer>();
        float    headTop      = headRenderer != null
                                        ? headRenderer.bounds.max.y
                                        : head.position.y + 0.12f;

        float yaw = head.eulerAngles.y;

        if (onHand)
        {
            // Out past the hand, horizontally away from your head: the
            // cat lands around 0.6 m from the face where both eyes fuse
            // it (the fit is world-space, so the push follows whichever
            // way you face when it runs). The lift is scaled too -
            // LocalHeight reads the model's own units, and the cat now
            // ships at CatHandScale of those.
            Vector3 away = hand.position - head.position;
            away.y = 0f;

            if (away.sqrMagnitude > 0.0001f)
                away = away.normalized * CatHandPush;
            else
                away = Vector3.zero;

            FitOneCat(assetId, hand,
                    hand.position +
                    Vector3.up * (LocalHeight(assetId) * CatHandScale * 0.425f) + away,
                    Quaternion.Euler(0f, yaw, 0f));
        }
        else
        {
            // The head cat keeps the cowboy-hat crown fit, scaled the
            // same way so it still nests on the crown rather than
            // hovering over it.
            FitOneCat(assetId, head,
                    new Vector3(head.position.x,
                            headTop + LocalHeight(assetId) * CatHeadScale * 0.375f,
                            head.position.z),
                    Quaternion.Euler(0f, yaw, 0f));
        }
    }

    // Send one cat's pose against an anchor transform: the local position
    // is the world point re-expressed in the anchor's space and the local
    // rotation is whatever takes the anchor's frame to the wanted world
    // facing - both immune to how the anchor happens to be oriented.
    private static void FitOneCat(int assetId, Transform anchor, Vector3 worldCentre,
            Quaternion worldRotation)
    {
        if (!Alive(assetId))
            return;

        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, assetId,
                anchor.InverseTransformPoint(worldCentre));
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, assetId,
                Quaternion.Inverse(anchor.rotation) * worldRotation);
    }

    // The asset's own height along its local up axis: a world-space AABB
    // would lie while the anchor is tilted (the hand hangs at spawn), and
    // the lift needs the true half-height either way.
    private static float LocalHeight(int assetId)
    {
        if (!Alive(assetId))
            return 0.14f;

        Transform t = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

        bool  has = false;
        float min = 0f;
        float max = 0f;

        foreach (Renderer renderer in t.GetComponentsInChildren<Renderer>(true))
        {
            Bounds b = renderer.bounds;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + new Vector3((i & 1) == 0 ? -b.extents.x : b.extents.x,
                                                        (i & 2) == 0 ? -b.extents.y : b.extents.y,
                                                        (i & 4) == 0 ? -b.extents.z : b.extents.z);

                float y = t.InverseTransformPoint(corner).y;

                if (!has)
                {
                    min = max = y;
                    has       = true;
                }
                else
                {
                    min = Mathf.Min(min, y);
                    max = Mathf.Max(max, y);
                }
            }
        }

        return has ? max - min : 0.14f;
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-ups (Console waits ten seconds per asset), so re-send both
    // cats once everyone has had twelve seconds to catch up - the fit runs
    // again after the re-anchor (the pose must land after BindObject has
    // re-parented it), and the song resend skips a source already playing.
    private static IEnumerator ResendCats()
    {
        int handId = catHandAssetId;
        int headId = catHeadAssetId;

        yield return new WaitForSeconds(12f);

        if (handId == catHandAssetId && Alive(handId))
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, handId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, handId, CatHandAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
            GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, handId,
                    Vector3.one * CatHandScale);
        }

        if (headId == catHeadAssetId && Alive(headId))
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, headId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, headId, CatHeadAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
            GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, headId,
                    Vector3.one * CatHeadScale);
            GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, headId, CatsSound,
                    CatsClip);
        }

        if (handId == catHandAssetId && headId == catHeadAssetId && Alive(handId) && Alive(headId))
            yield return FitCats();
    }

    public static void RemoveCats()
    {
        // Cancels a piece-spawn still waiting on its download, so the
        // stale run cannot toast or flip the switch after this removal.
        catsSpawnEpoch++;

        DestroyAsset(catHandAssetId);
        DestroyAsset(catHeadAssetId);

        catHandAssetId = -1;
        catHeadAssetId = -1;
        catsSpawnEpoch++;
    }

    // ---------------------------------------------------------------------
    // Big TV: the console bundle's TV, sized up and dropped into the
    // Critters map five metres in front of you, playing the full video off
    // this repo's releases. The file is 295 MB - far past raw.githubusercontent's
    // 100 MB cap - and release assets run to 2 GB, answer Range requests and
    // cost one redirect that Unity follows. The prefab's screen is a builtin
    // Plane whose normal lands on the root's +X with the picture upright at
    // Euler(270, 0, 0), so a single yaw that swings +X at your head is the
    // whole orientation. Networked like every other asset here: the whole
    // room gets the set, and every client streams the video.
    // ---------------------------------------------------------------------

    private const string TvBundle      = "consolehamburburassets";
    private const string TvAsset       = "TV";
    private const string TvVideoObject = "VideoPlayer";

    private const string TvVideoUrl =
            "https://github.com/OMalley1112/RIFTIX-Menu/releases/download/v1.3.2/dadcar.mp4";

    // The Critters spot every menu's TravisCritters stands on, plus the
    // radius that says "already in Critters" - outside it the button runs
    // the City->Critters transition first (null-safe: a missed trigger just
    // fails the re-check below and the button backs off).
    private static readonly Vector3 CrittersAnchor = new(229.5867f, -98.26467f, 178.8833f);
    private const float CrittersRadius = 250f;

    // How far ahead of your head the set stands.
    private const float TvDistance = 5f;

    // The body measures 4.09 x 2.53 x 0.73 m at scale 1 (screen 3.59 x
    // 1.96 m), so 1.6 puts a 6.5 x 4 m TV in front of you. The prefab's
    // origin sits at the body's centre, so the floor point needs half the
    // scaled height (4.05 / 2) added to stand it on the ground.
    private static readonly Vector3 TvScale = Vector3.one * 1.6f;
    private const float TvHalfHeight = 2.02f;

    private static int tvAssetId = -1;

    // Bumped on every press, removal and room reset: a spawn coroutine that
    // waited through a teleport belongs to exactly one press, and must not
    // place a set for a toggle that has since been cancelled.
    private static int tvSpawnEpoch;

    public static string BigTVDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Big TV");

        return
                $"Big TV: {(button != null && button.enabled
                                     ? "<color=green>ON</color>"
                                     : "<color=red>OFF</color>")}";
    }

    public static void SpawnBigTV()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Big TV");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        CoroutineManager.Instance.StartCoroutine(BigTVSpawn(++tvSpawnEpoch));
    }

    public static void RemoveBigTV()
    {
        // Cancels a spawn that is still waiting on the teleport.
        tvSpawnEpoch++;

        DestroyAsset(tvAssetId);

        tvAssetId = -1;
    }

    // The set only makes sense inside Critters, so measure first and run
    // the City->Critters transition when the anchor is out of range; one
    // frame later the teleport has landed and the check runs again. After
    // that it is the Travis placement: five metres ahead, standing on
    // whatever is under that spot, turned to face you.
    private static IEnumerator BigTVSpawn(int epoch)
    {
        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                     ? localRig.head.rigTarget.transform
                                     : null;

        if (head == null)
        {
            SetSwitchOff("Big TV");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            yield break;
        }

        if (Vector3.Distance(head.position, CrittersAnchor) > CrittersRadius)
        {
            ConsoleUtils.TeleportToMap("Critters");

            // Let the teleport land before measuring again.
            yield return null;

            localRig = VRRig.LocalRig;
            head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                               ? localRig.head.rigTarget.transform
                               : null;

            // Before EITHER failure branch: a superseded spawn (toggle
            // off/on, RemoveBigTV, room reset all bump the epoch) must
            // not flip the switch or toast while the newer spawn is in
            // flight - that orphaned the new TV's id behind a row that
            // read OFF.
            if (tvSpawnEpoch != epoch)
                yield break;

            if (head == null)
            {
                SetSwitchOff("Big TV");

                if (!Preferences.RestoringButtonStates)
                    NotifiLib.SendNotification("Could not find your head - try again inside a room.");

                yield break;
            }

            if (Vector3.Distance(head.position, CrittersAnchor) > CrittersRadius)
            {
                SetSwitchOff("Big TV");

                if (!Preferences.RestoringButtonStates)
                    NotifiLib.SendNotification("Could not reach the Critters map - teleport there first.");

                yield break;
            }
        }

        if (tvSpawnEpoch != epoch)
            yield break;

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Five metres ahead of you, dropped onto the floor of Critters and
        // raised by half its own height - the prefab's origin is the body's
        // centre, not its feet.
        Vector3 rayOrigin = head.position + forward * TvDistance;
        Vector3 position  = rayOrigin;

        if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, 12f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 1f;

        position.y += TvHalfHeight;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = -forward;

        toPlayer.Normalize();

        // Euler(270, 0, 0) is the prefab's own rotation - screen on the
        // root's +X, picture upright - so the yaw that swings +X at your
        // head leaves the image upright and unmirrored.
        Quaternion rotation =
                Quaternion.Euler(0f, Vector3.SignedAngle(Vector3.right, toPlayer, Vector3.up), 0f) *
                Quaternion.Euler(270f, 0f, 0f);

        if (tvSpawnEpoch != epoch)
            yield break;

        tvAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). Colliders go, because
        // a 6.5 m slab in a walkway would otherwise shove players around.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, TvBundle, TvAsset, tvAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, tvAssetId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, tvAssetId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, tvAssetId, rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, tvAssetId, TvScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, tvAssetId, TvVideoObject,
                TvVideoUrl);

        NotifiLib.SendNotification("Big TV is up.");

        CoroutineManager.Instance.StartCoroutine(ResendBigTV());
    }

    // The 16 MB bundle is slower than Travis's: anyone still pulling it
    // when the spawn went out would drop the placement (Console waits ten
    // seconds per asset), so re-send everything at twelve seconds. The
    // video url goes too - SetVideoURL skips a clip that is already
    // playing, so playback does not restart on this pass.
    private static IEnumerator ResendBigTV()
    {
        int id = tvAssetId;

        yield return new WaitForSeconds(12f);

        if (id < 0 || tvAssetId != id || !Alive(id))
            yield break;

        Transform tv = GTConsole.ConsoleAssets[id].AssetObject.transform;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, tv.position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, tv.rotation);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id, TvScale);
        GTConsole.ExecuteCommand("asset-setvideo", ReceiverGroup.All, id, TvVideoObject, TvVideoUrl);
    }

    private static bool Alive(int assetId) =>
            assetId >= 0 &&
            GTConsole.ConsoleAssets.TryGetValue(assetId, out GTConsole.ConsoleAsset asset) &&
            asset.AssetObject != null;

    // Destroy by REQUESTED id, never by Alive: a fresh spawn is not in
    // the table until its bundle finishes loading, so an Alive guard
    // skipped the destroy during the download window and the asset
    // landed later with nobody holding its id - it stood in the room
    // until the next room change (and rode every future joiner in).
    // Console's destroy handler waits up to ten seconds for the id, so
    // this also cancels a spawn that has not landed yet.
    private static void DestroyAsset(int assetId)
    {
        if (assetId >= 0)
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, assetId);
    }

    // Assign a runtime-built material to a renderer and hook its
    // cleanup. Unity does NOT free a Material when the GameObject using
    // it dies, so every flash / bullet / ball / gore chunk / steam puff
    // used to leak one per shot until the next scene load - the
    // cleaner takes the material down with the object.
    private static void SetFxMaterial(Renderer renderer, Material material)
    {
        if (renderer == null || material == null)
            return;

        renderer.material = material;

        RiftixMaterialCleaner cleaner = renderer.GetComponent<RiftixMaterialCleaner>();

        if (cleaner == null)
            cleaner = renderer.gameObject.AddComponent<RiftixMaterialCleaner>();

        cleaner.Track(material);
    }

    // Console clears every asset when the room is left (ClearConsoleAssets):
    // every switch goes with them, so they must read OFF again instead of
    // claiming assets that no longer exist.
    public static void ResetSwitches()
    {
        SetSwitchOff("TikTok Picture");
        SetSwitchOff("Holy Picture");
        SetSwitchOff("Big TV");
        SetSwitchOff("Thor Hammer");
        SetSwitchOff("Cowboy Set");
        SetSwitchOff("Cats");
        SetSwitchOff("Travis");
        SetSwitchOff("OMALLEY");
        SetSwitchOff("3 bros");
        SetSwitchOff("Steam Icon");
        SetSwitchOff("Jurassic Logo");
        SetSwitchOff("King Minos");
        SetSwitchOff("Ripper");
        SetSwitchOff("Dummy");
        SetSwitchOff("Countdown");
        SetSwitchOff("Tornado");
        SetSwitchOff("2026 Peak");
        SetSwitchOff("Wendigo");
        SetSwitchOff("Doom Slayer");
        SetSwitchOff("Skinwalker");
        SetSwitchOff("Demon Domain");
        SetSwitchOff("DOOM SSG");
        SetSwitchOff("DOOM Shield");

        // The guns and hand tools the list above forgot: without these
        // the rows read ON with no asset behind them after a room change,
        // and the first press is a wasted no-op remove.
        SetSwitchOff("BFG 9000");
        SetSwitchOff("BFG 10000");
        SetSwitchOff("Portal Gun");
        SetSwitchOff("Scythe");
        SetSwitchOff("Keyboard Sword");
        SetSwitchOff("Mahoraga");

        pictureAssetId    = -1;
        hammerAssetId     = -1;
        travisAssetId     = -1;
        memorialAssetId   = -1;
        threeBrosAssetId  = -1;
        logoAssetId       = -1;
        minosAssetId      = -1;
        catHandAssetId    = -1;
        catHeadAssetId    = -1;

        // The Peak's fade is a local show hung on a copy the room just
        // took with it: drop both ids and lower the flag so a fade still
        // mid-run stops instead of trying to destroy a dead asset.
        peakAssetId         = -1;
        peakOldId           = -1;
        PeakFadeRequested   = false;

        // The tornado's roam only means something while its room does:
        // drop the id and forget which columns this client was allowed to
        // walk, or the next room starts with a phantom owner.
        tornadoAssetId = -1;
        tornadoOwned.Clear();

        // The wendigo is equally room-bound: its id goes with the room
        // that held the asset.
        wendigoAssetId = -1;
        doomSlayerAssetId = -1;
        skinwalkerAssetId = -1;
        skinwalkerMimic = false;

        // Mahoraga likewise: the stale id made its spawn guard
        // (id >= 0) refuse every spawn in the next room.
        mahoragaAssetId = -1;

        // Portal gun, scythe and keyboard sword are room-bound the same
        // way - ClearConsoleAssets took the assets, so the ids and the
        // secondary pieces (the portal itself, the sword's wind) go too,
        // or their spawn guards block the next room's spawns.
        portalGunAssetId = -1;
        portalAssetId    = -1;
        scytheAssetId    = -1;
        kbSwordAssetId   = -1;
        kbWindAssetId    = -1;

        // The flail is room-bound the same way: the id goes with the room
        // that held the asset, or its spawn guard blocks the next room's
        // spawn (the rope watcher dies on its own when Alive turns false).
        flailAssetId = -1;

        // The shotgun and the demons it hunts are room-bound too: the
        // id, the kick/flash state and every hit point table go with
        // the room that held the assets.
        ssgAssetId = -1;
        DropSsgFX();
        demonHp.Clear();
        demonBaseScale.Clear();
        demonDying.Clear();

        // The BFG is room-bound the same way: the id and every scrap
        // of ball, spark and beam in the air go with the room.
        bfgAssetId = -1;
        DropBfgFX();

        // The BFG 10000 likewise: the id, the charge clock and every
        // lock-on beam go with the room - a charge mid-run must not
        // fire into the next one.
        bfg10kAssetId = -1;
        DropBfg10kFX();

        // The shield likewise: its id goes with the room that held the
        // asset, and the trigger edges that were driving the spin go
        // with it - a stale "running" would swallow the next press.
        // The grip edge and the flight flag too: a throw in the air
        // when the room dies must not come back to bite the next one.
        shieldAssetId         = -1;
        shieldTriggerWasHeld  = false;
        shieldSpinRunning     = false;
        shieldGripWasHeld     = false;
        shieldRStartWasHeld   = false;
        shieldFlying          = false;
        shieldGrabbed         = false;
        shieldHandleRestKnown = false;
        shieldThrowEpoch++;
        shieldHandleEpoch++;
        shieldGrabBlendStart  = 0f;

        // The domain's four assets live in the room too; the black paint
        // on this client's rig does not, so it goes back up here.
        domainEpoch++;
        domainArenaId = -1;
        domainHornsId = -1;
        domainSwordId = -1;
        domainGuardId = -1;
        DomainRestoreRig();

        // The room going away takes the hat and the gun with it, so the
        // bullet and the flash go too - and any rig this client was
        // staging gets stood back up and unhidden.
        cowboyHatAssetId = -1;
        cowboyGunAssetId = -1;
        DropCowboyFX();
        RestoreCowboyKills();

        // Cancels a Big TV spawn still waiting on a teleport, then forgets
        // the set that the room just took with it.
        tvSpawnEpoch++;
        tvAssetId = -1;

        // Same for the Holy Picture's teleport-waiting spawn and rise, plus
        // this client's local glow.
        holySpawnEpoch++;
        holyRiseEpoch++;
        holyAssetId   = -1;
        holyFxAssetId = -1;
        holyFxMinY    = float.NegativeInfinity;
        DropHolyFX();

        // The countdown's board and song live in the room, so the reset
        // taking the assets takes them - only the epoch (pending spawns,
        // the rise and float, the song resend) and the local show hung on
        // the board are ours to cancel here.
        countdownEpoch++;
        countdownAssetId  = -1;
        countdownSongId   = -1;
        countdownFxAssetId = -1;
        DropCountdownFX();

        // The finale's world is local to this client, so the room going
        // away takes it too: maps back up, gravity back on, sky restored.
        // The next board attach re-stamps the finale day by itself.
        countdownRestOverride = null;
        countdownFinaleDay    = System.DateTime.MinValue;
        StopFinale();

        // The night was applied on this client whatever raised it - our
        // switch or another admin's command - and the room it belonged to
        // is gone, so the daylight goes back up here too. Nothing to send:
        // there is no room left to send it to.
        if (dinoAtmosphereOwner >= 0)
        {
            dinoAtmosphereOwner = -1;

            if (BetterDayNightManager.instance != null)
            {
                BetterDayNightManager.instance.ClearTimeOfDay(true);
                BetterDayNightManager.instance.ClearFixedWeather(true);
            }
        }

        RipperReset();

        RemoveDummy();

        steamIconId            = -1;
        steamIconOnHand        = false;
        steamIconMaterials     = null;
        steamIconLight         = null;
        steamIconParticles     = null;
        steamIconSparks        = null;
        steamIconTrail         = null;
        steamIconHasSmoothPos  = false;

        // Networked animation state: the room's snapshots, the icon this
        // client was drawing on behalf of a remote spawner, and the shared
        // epoch - all meaningless once the room's assets are gone.
        steamIconStates.Clear();
        steamIconRemoteId       = -1;
        steamIconRemoteAdopted  = false;
        steamIconStartTime      = 0f;
        steamIconElapsed        = 0f;

        if (steamIconShockwave != null)
        {
            UnityEngine.Object.Destroy(steamIconShockwave);
            steamIconShockwave    = null;
            steamIconShockwaveMat = null;
        }
    }

    private static void SetSwitchOff(string buttonText)
    {
        ButtonInfo button = Buttons.GetIndex(buttonText);

        if (button != null)
            button.enabled = false;
    }

    // ---------------------------------------------------------------------
    // Rick & Morty portal gun and the Scythe of the Dark Doom, both built
    // by Assets/Build Portal Bundle in the 2022.3.2f1 bundle project and
    // committed to this repo under bundles/riftix_portalgun (gun + portal
    // together) and bundles/riftix_scythe - ServerData has no room for
    // them, so Console falls back to RiftixAssetsURL when the download
    // there misses. Both ride your left hand. Grip on the gun's hand opens
    // the green portal a couple of metres in front of your face (its +Z
    // points back at you, the way the show's disc faces its shooter) with
    // the baked whoosh, grip again closes it. Swinging the scythe into
    // another player's head runs the same networked silkick the admin gun
    // uses: moderation only, and every spawn here is behind CanSpawn, so a
    // non-admin gets the refusal toast instead of the bundle.
    // ---------------------------------------------------------------------

    private const string PortalGunBundle = "riftix_portalgun";
    private const string PortalGunAsset  = "PortalGunRiftix";
    private const string PortalAsset     = "PortalRiftix";

    private const string ScytheBundle = "riftix_scythe";
    private const string ScytheAsset  = "ScytheRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int PortalGunAnchor = 1;
    private const int ScytheAnchor    = 1;

    // How far in front of your face the portal opens, how close the blade
    // must get to a head to count as a swing, and the pause between kicks
    // (a blade resting near someone cannot machine-gun the room out).
    private const float PortalDistance    = 2.2f;
    private const float SwingReach        = 1.05f;
    private const float SwingKickCooldown = 2.5f;

    // How far the grip sits up the held item's own shaft from its bottom
    // (the wrapper origin is the model's centre, so the fit lifts the
    // origin until the grip lands in the palm instead of the wrist).
    private const float PortalGripFromBottom = 0.025f;
    private const float ScytheGripFromBottom = 0.28f;

    private static int portalGunAssetId = -1;
    private static int portalAssetId    = -1;
    private static int scytheAssetId    = -1;

    public static string PortalGunDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Portal Gun");

        return
                $"Portal Gun: {(button != null && button.enabled
                                              ? "<color=green>ON</color>"
                                              : "<color=red>OFF</color>")}";
    }

    public static string ScytheDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Scythe");

        return
                $"Scythe: {(button != null && button.enabled
                                            ? "<color=green>ON</color>"
                                            : "<color=red>OFF</color>")}";
    }

    public static void SpawnPortalGun()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists
            // (a real press gets the reason).
            SetSwitchOff("Portal Gun");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (portalGunAssetId >= 0)
            return;

        portalGunAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). Left hand, colliders
        // out - a held collider lets you climb your own gear. The portal
        // waits for the grip because it shares this bundle: two asset-spawns
        // from one bundle at once race LoadFromMemory (the cats' lesson).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, PortalGunBundle, PortalGunAsset,
                portalGunAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, portalGunAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, portalGunAssetId,
                PortalGunAnchor, PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, portalGunAssetId,
                Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, portalGunAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("Portal gun on. Grip to open the portal.");

        CoroutineManager.Instance.StartCoroutine(PortalTrigger());
        CoroutineManager.Instance.StartCoroutine(ResendPortalGun());
        CoroutineManager.Instance.StartCoroutine(FitPortalGun());
    }

    public static void RemovePortalGun()
    {
        DestroyAsset(portalAssetId);
        DestroyAsset(portalGunAssetId);

        portalAssetId    = -1;
        portalGunAssetId = -1;
    }

    // Only the owner drives the portal: grip edges toggle it, and every
    // position command goes out with ReceiverGroup.All so the room sees the
    // same disc at the same spot. The loop dies with the gun or the room.
    private static IEnumerator PortalTrigger()
    {
        // The bundle lands asynchronously: Alive is false the instant
        // this starts (Unity runs it to its first yield on the spot), so
        // the old while failed on frame one and the grip NEVER opened a
        // portal for the whole session. Wait for the gun, then watch it.
        float giveUp = Time.time + 12f;

        while (!Alive(portalGunAssetId) && Time.time < giveUp)
            yield return null;

        // Prime the edge from the real grip state: if you are already
        // squeezing when the gun comes up, that hold must open the
        // portal on its way OUT, not fire a phantom edge on frame one.
        bool  wasDown  = ControllerInputPoller.instance.leftGrab;
        float nextEdge = 0f;

        while (Alive(portalGunAssetId))
        {
            bool down = ControllerInputPoller.instance.leftGrab;

            if (down && !wasDown && Time.time >= nextEdge)
            {
                nextEdge = Time.time + 0.8f;

                // Toggle by REQUESTED id, not by Alive: a portal still
                // downloading is just as much "up" as a visible one, and
                // spawning a second here orphaned the first (nobody ever
                // held its id again). asset-destroy waits up to ten
                // seconds for the id, so this also cancels a late land.
                if (portalAssetId >= 0)
                {
                    GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, portalAssetId);
                    portalAssetId = -1;
                }
                else
                {
                    VRRig     localRig = VRRig.LocalRig;
                    Transform head     = localRig != null && localRig.head != null &&
                                         localRig.head.rigTarget != null
                                                 ? localRig.head.rigTarget.transform
                                                 : null;

                    if (head != null)
                    {
                        portalAssetId = GTConsole.GetFreeAssetID();

                        Vector3    forward = head.forward;
                        Vector3    pos     = head.position + forward * PortalDistance;
                        Quaternion rot     = Quaternion.LookRotation(-forward);

                        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, PortalGunBundle,
                                PortalAsset, portalAssetId);
                        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All,
                                portalAssetId);
                        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All,
                                portalAssetId, pos);
                        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All,
                                portalAssetId, rot);
                    }
                }
            }

            wasDown = down;

            yield return null;
        }

        // Gun gone (or toggle off): take the portal with it - by id, so a
        // portal mid-download is cancelled instead of orphaned.
        if (portalAssetId >= 0)
        {
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, portalAssetId);
            portalAssetId = -1;
        }
    }

    // Anyone still downloading the bundle when the spawn went out would drop
    // the follow-up commands (Console waits ten seconds for the asset), so
    // re-send the grip once everyone has had twelve seconds to catch up. The
    // anchor goes first: BindObject re-parents, so the zero pose must land
    // after it rather than be re-parented away.
    private static IEnumerator ResendPortalGun()
    {
        int id = portalGunAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || portalGunAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, PortalGunAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitPortalGun());
    }

    // World-space fit for the held gun: a wrist bone's "zero" is never
    // level, so the pose is computed in world space and re-expressed
    // against the anchor - the trick FitOneCat uses. The origin is lifted
    // until the grip (which sits gripFromBottom up the model) lands in the
    // palm, and the yaw follows your head so the barrel points where you
    // look. One shot: the anchor keeps the pose afterwards as the hand
    // moves.
    private static IEnumerator FitPortalGun()
    {
        int assetId = portalGunAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || portalGunAssetId != assetId)
            yield break;

        // Anchor commands land first (Console runs commands in order).
        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null)
            yield break;

        Transform hand = localRig.leftHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        // Barrel down +Z, grip down: level in the world, aimed where you look.
        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3    worldCentre   = hand.position +
                                   Vector3.up * (LocalHeight(assetId) * 0.5f - PortalGripFromBottom);

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    public static void SpawnScythe()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Scythe");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (scytheAssetId >= 0)
            return;

        scytheAssetId = GTConsole.GetFreeAssetID();

        // Same run as the hammer: spawn, colliders out, left-hand anchor,
        // placeholder zero pose (FitCats' trick - the anchored zero lands
        // in the palm). The lightning loop is baked on the wrapper playing
        // on awake, with asset-playsound as the backstop for anyone the
        // first pass missed.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ScytheBundle, ScytheAsset,
                scytheAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, scytheAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, scytheAssetId, ScytheAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, scytheAssetId,
                Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, scytheAssetId,
                Quaternion.identity);
        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, scytheAssetId, "Sound", null);

        NotifiLib.SendNotification("Scythe on. Swing it at a player to kick them.");

        CoroutineManager.Instance.StartCoroutine(WatchScytheSwing(scytheAssetId));
        CoroutineManager.Instance.StartCoroutine(ResendScythe());
        CoroutineManager.Instance.StartCoroutine(FitScythe());
    }

    public static void RemoveScythe()
    {
        DestroyAsset(scytheAssetId);

        scytheAssetId = -1;
    }

    private static IEnumerator ResendScythe()
    {
        int id = scytheAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || scytheAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, ScytheAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitScythe());
    }

    // Same world-space fit as the gun: lift the origin until the grip
    // (ScytheGripFromBottom up the shaft) sits in the palm, and turn the
    // blade to face where you look - the hook points -Z in the wrapper, so
    // the extra 180 of yaw swings it forward like an axe head instead of
    // trailing behind your wrist.
    private static IEnumerator FitScythe()
    {
        int assetId = scytheAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || scytheAssetId != assetId)
            yield break;

        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null)
            yield break;

        Transform hand = localRig.leftHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y + 180f, 0f);
        Vector3    worldCentre   = hand.position +
                                   Vector3.up * (LocalHeight(assetId) * 0.5f - ScytheGripFromBottom);

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    // The blade kicks whoever it touches: every frame the scythe's origin
    // is measured against every other rig's head, and a hit inside the
    // reach runs the networked silkick - the exact command the admin kick
    // gun uses, so receivers apply Console's own rules (an admin target is
    // protected unless the sender is a super admin). The gate is CanSpawn
    // at spawn time plus this admin re-check: this is moderation, not a
    // toy for everyone, and the 2.5 s cooldown stops a blade held against
    // someone from sweeping the whole room.
    private static IEnumerator WatchScytheSwing(int assetId)
    {
        // The bundle lands asynchronously: Alive is false the instant
        // this starts (Unity runs it to its first yield on the spot),
        // so the old while failed on frame one and the swing-kick
        // never armed. Wait for the blade, then watch it.
        float giveUp = Time.time + 12f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        float nextKick = 0f;

        while (Alive(assetId) && HamburburData.LocalAdminAccess)
        {
            if (Time.time >= nextKick)
            {
                Transform blade = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

                foreach (VRRig rig in VRRigCache.ActiveRigs)
                {
                    if (rig == null || rig == VRRig.LocalRig || rig.Creator == null)
                        continue;

                    Vector3 target = rig.headMesh != null
                                             ? rig.headMesh.transform.position
                                             : rig.transform.position;

                    if ((blade.position - target).sqrMagnitude > SwingReach * SwingReach)
                        continue;

                    nextKick = Time.time + SwingKickCooldown;

                    GTConsole.ExecuteCommand("silkick", ReceiverGroup.All, rig.Creator.UserId);
                    NotifiLib.SendNotification("Swing kicked " + rig.Creator.NickName);

                    break;
                }
            }

            yield return null;
        }
    }

    // ---------------------------------------------------------------------
    // Dark Ages flail - bundles/riftix_flail, built by Assets/BuildFlail
    // Bundle in the 6000.2.9f1 bundle project. Right-hand weapon: the
    // handle rides the palm, and the fourteen link chain plus the spiked
    // ball are driven every frame off the model's OWN bone chain by a
    // verlet rope (WatchFlailRope) - the ball lags behind the fist,
    // swings in arcs, goes taut and slack, and bounces off the floor
    // like a real flail instead of being glued to your wrist. Swing the
    // ball into another player: they are crushed FLAT for a beat, then
    // run through the networked silkick - the exact command the admin
    // kick gun uses, so receivers apply Console's own rules (an admin
    // target is protected unless the sender is a super admin). The gate
    // is CanSpawn at spawn time plus the admin re-check in the watcher:
    // this is moderation, not a toy for everyone, and the 2.5 s
    // cooldown stops a ball resting on someone from sweeping the room.
    // Same Console asset run as the scythe (spawn, colliders out,
    // right-hand anchor, world-space palm fit, 12 s re-fit).
    // ---------------------------------------------------------------------

    private const string FlailBundle = "riftix_flail";
    private const string FlailAsset  = "FlailRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int FlailAnchor = 2;

    // How much slack the ball gets around a head (over its own radius),
    // and the pause between crushes (a ball resting on someone cannot
    // machine-gun the room out).
    private const float FlailHitReach     = 0.45f;
    private const float FlailKickCooldown = 2.5f;

    // Rope tuning: heavy enough that the ball HANGS and whips instead of
    // floating, damped enough that it settles rather than vibrating, and
    // iterated enough that the chain never visibly stretches past its
    // bind-pose length when the fist snaps to a stop. Damping is per
    // SUBSTEP (two per frame), so 0.98 leaves ~5% of the swing speed
    // after one still second: it lags on a snap but stops spinning on
    // its own instead of orbiting the fist forever. The speed clamp is
    // the solver's safety net - a teleporting anchor must not hand the
    // rope more ground than the constraints can pull back next frame.
    private const float FlailGravity  = -13f;
    private const float FlailDamping  = 0.98f;
    private const float FlailMaxSpeed = 12f;
    private const int   FlailIters    = 3;
    private const int   FlailSubsteps = 2;

    private static int flailAssetId = -1;

    public static string FlailDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Dark Ages Flail");

        return
                $"Dark Ages Flail: {(button != null && button.enabled
                                             ? "<color=green>ON</color>"
                                             : "<color=red>OFF</color>")}";
    }

    public static void SpawnFlail()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Dark Ages Flail");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (flailAssetId >= 0)
            return;

        flailAssetId = GTConsole.GetFreeAssetID();

        // Same run as the scythe: spawn, colliders out - a held collider
        // lets you climb your own gear - right-hand anchor, placeholder
        // zero pose (FitOneCat's trick - the anchored zero lands in the
        // palm).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, FlailBundle, FlailAsset,
                flailAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, flailAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, flailAssetId, FlailAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, flailAssetId,
                Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, flailAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("Dark Ages flail on. Swing the ball at a player to crush them flat and fling them.");

        CoroutineManager.Instance.StartCoroutine(WatchFlailRope(flailAssetId));
        CoroutineManager.Instance.StartCoroutine(ResendFlail());
        CoroutineManager.Instance.StartCoroutine(FitFlail());
        CoroutineManager.Instance.StartCoroutine(WatchFlailFit());
    }

    public static void RemoveFlail()
    {
        DestroyAsset(flailAssetId);

        flailAssetId = -1;
    }

    // The bundle lands asynchronously: anyone still downloading when the
    // spawn went out would drop the follow-up commands (Console waits ten
    // seconds for the asset), so re-send the anchor once everyone has had
    // twelve seconds to catch up. The anchor goes first: BindObject
    // re-parents, so the zero pose must land after it rather than be
    // re-parented away.
    private static IEnumerator ResendFlail()
    {
        int id = flailAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || flailAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, FlailAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitFlail());
    }

    // Same world-space fit as the scythe and the sword, on the RIGHT
    // hand: lift the origin until the Grip marker (the handle's centre)
    // sits in the palm, and turn the model to face where you look. The
    // grip-from-bottom is measured from the marker and the model's own
    // bounds at fit time - nothing baked - and the ball already hangs
    // below the handle from the bundle's rest pose, so the flail dangles
    // from the fist the moment it lands.
    private static IEnumerator FitFlail()
    {
        int assetId = flailAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || flailAssetId != assetId)
            yield break;

        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.rightHandTransform == null || localRig.rightHandTransform.parent == null)
            yield break;

        Transform hand = localRig.rightHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y + 180f, 0f);

        Transform root = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
        Transform grip = root.Find("Grip");

        // How far the grip sits up the model from its bottom: the marker's
        // local Y plus half the local height (the wrapper origin IS the
        // bounds centre, so the bottom sits half a height below it).
        float gripLocalY       = grip != null ? root.InverseTransformPoint(grip.position).y : 0f;
        float gripFromBottom   = gripLocalY + LocalHeight(assetId) * 0.5f;
        Vector3 worldCentre    = hand.position +
                                 Vector3.up * (LocalHeight(assetId) * 0.5f - gripFromBottom);

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    // The fit is not a one-shot. The anchor is a command sent while the
    // bundle may still be downloading, and if BindObject lands LATE (or
    // never), the flail keeps whatever pose it had - parked in world
    // space, never moving when you turn or walk, while every properly
    // anchored console asset follows your hand. This watchdog keeps it
    // honest: whenever the asset is not parented to the right hand it
    // re-sends the anchor (throttled) AND parks the flail on the palm in
    // WORLD space so it tracks either way; the moment the anchor binds
    // it verifies the local pose once against the palm fit (healing the
    // late-anchor misalignment immediately instead of waiting for the
    // 12 s resend), then gets out of the way - once bound, parenting is
    // exactly how the scythe and the cats follow, so no further pose
    // commands are needed and a swung wrist rotates the flail instead
    // of fighting it.
    private static IEnumerator WatchFlailFit()
    {
        int assetId = flailAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || flailAssetId != assetId)
            yield break;

        bool  verified   = false;
        float nextFit    = 0f;
        float nextAnchor = Time.time + 2f;

        while (Alive(assetId) && flailAssetId == assetId)
        {
            VRRig localRig = VRRig.LocalRig;

            if (localRig != null && localRig.headMesh != null &&
                localRig.rightHandTransform != null && localRig.rightHandTransform.parent != null)
            {
                Transform hand = localRig.rightHandTransform.parent;
                Transform head = localRig.headMesh.transform;
                Transform root = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

                bool bound = root.parent == hand;

                if (!bound)
                {
                    verified = false;

                    if (Time.time >= nextAnchor)
                    {
                        nextAnchor = Time.time + 2f;

                        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, assetId,
                                FlailAnchor, PhotonNetwork.LocalPlayer.ActorNumber);
                    }
                }

                if (Time.time >= nextFit)
                {
                    nextFit = Time.time + 0.3f;

                    Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y + 180f, 0f);

                    Transform grip = root.Find("Grip");

                    float gripLocalY     = grip != null ? root.InverseTransformPoint(grip.position).y : 0f;
                    float gripFromBottom = gripLocalY + LocalHeight(assetId) * 0.5f;
                    Vector3 worldCentre  = hand.position +
                                     Vector3.up * (LocalHeight(assetId) * 0.5f - gripFromBottom);

                    if (bound)
                    {
                        // One verification per bind: if the pose is off
                        // (the anchor landed after the spawn fit ran
                        // against the wrong parent), snap it back to the
                        // palm once, then leave the parenting alone.
                        if (!verified)
                        {
                            Vector3   wantLocal    = hand.InverseTransformPoint(worldCentre);
                            Quaternion wantLocalRot = Quaternion.Inverse(hand.rotation) * worldRotation;

                            if ((root.localPosition - wantLocal).sqrMagnitude > 0.000001f ||
                                Quaternion.Angle(root.localRotation, wantLocalRot) > 0.2f)
                                FitOneCat(assetId, hand, worldCentre, worldRotation);

                            verified = true;
                        }
                    }
                    else if ((root.position - worldCentre).sqrMagnitude > 0.000001f ||
                             Quaternion.Angle(root.rotation, worldRotation) > 0.2f)
                    {
                        // Unbound: track the palm with WORLD pose
                        // commands so the flail changes position when
                        // you turn and move even before the anchor
                        // (re)sends land.
                        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All,
                                assetId, worldCentre);
                        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All,
                                assetId, worldRotation);
                    }
                }
            }

            yield return null;
        }
    }

    // The rope: wait for the flail (and the fit, which runs on the same
    // two-frame delay), capture the chain's bind pose ONCE - ordered bone
    // chain, segment lengths, rest directions and rotations - then every
    // frame integrate a verlet rope from the handle's attach point,
    // re-impose the segment lengths so the chain never stretches, bounce
    // the ball off the floor, and write the result back into the model's
    // own bones so the skinned chain mesh follows. The ball's world point
    // doubles as the hit probe: near another player's head, crush them
    // flat and silkick them.
    private static IEnumerator WatchFlailRope(int assetId)
    {
        // The bundle lands asynchronously: Alive is false the instant
        // this starts (Unity runs it to its first yield on the spot), so
        // wait for the flail, then give the fit time to land before the
        // bind pose is measured.
        float giveUp = Time.time + 12f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId))
            yield break;

        yield return new WaitForSeconds(0.5f);

        if (!Alive(assetId) || flailAssetId != assetId)
            yield break;

        Transform root = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

        // The rip ships three skinned meshes: handle, chain, ball.
        SkinnedMeshRenderer chainSkin = null;
        SkinnedMeshRenderer ballSkin  = null;

        foreach (SkinnedMeshRenderer skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            string lower = skin.name.ToLowerInvariant();

            if (lower.Contains("sphere"))
                ballSkin = skin;
            else if (lower.Contains("chain") || lower.Contains("links"))
                chainSkin = skin;
        }

        if (chainSkin == null || ballSkin == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Flail rope: skins missing chain=" +
                    (chainSkin != null) + " ball=" + (ballSkin != null) + " - rigid fallback");

            yield break;
        }

        // Unique bones of both meshes, ordered from the handle outward:
        // the root is the bone whose parent is NOT one of us, then each
        // next bone is the nearest unused one - a linear chain walked by
        // proximity, immune to whatever order the importer laid them in.
        List<Transform> pool = new();

        void Offer(Transform bone)
        {
            if (bone != null && !pool.Contains(bone))
                pool.Add(bone);
        }

        foreach (Transform bone in chainSkin.bones)
            Offer(bone);

        foreach (Transform bone in ballSkin.bones)
            Offer(bone);

        if (pool.Count < 2)
        {
            UnityEngine.Debug.Log("[RIFTIX] Flail rope: only " + pool.Count +
                    " bones - rigid fallback");

            yield break;
        }

        // The anchor: the pooled bone whose own parent is OUTSIDE the
        // pool - the handle's bone (Flail_ARM). The rope must hang from
        // the HANDLE, not from whatever sits above it: picking the
        // parent here instead would anchor the flail at the model's
        // root and let the handle itself dangle on the rope.
        Transform attach = null;

        foreach (Transform bone in pool)
        {
            if (bone.parent != null && !pool.Contains(bone.parent))
            {
                attach = bone;

                break;
            }
        }

        if (attach == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Flail rope: no rigid anchor - rigid fallback");

            yield break;
        }

        // The anchor is the HANDLE's own bone (root, child of Flail_ARM)
        // and it must LEAVE the pool here: the nearest-neighbour walk
        // below only skips it on the first pick, so it used to come back
        // in as a free rope joint - the write-back then overwrote its
        // world transform every frame with a simulated point, dragging
        // the handle mesh (skinned to that very bone) out of the palm
        // until the whole model sank through the air and tumbled. Rigid
        // in the fist, rope starts at the first link.
        pool.Remove(attach);

        if (pool.Count < 2)
        {
            UnityEngine.Debug.Log("[RIFTIX] Flail rope: only " + pool.Count +
                    " free bones after anchoring - rigid fallback");

            yield break;
        }

        List<Transform> bones = new();
        List<Vector3>   rest  = new();

        // Root: the pooled bone closest to the ANCHOR (its child - the
        // chain's first link, sitting ON the handle's tip). The anchor
        // itself is excluded: it is the fist's own bone and stays rigid.
        Transform best = null;
        float     bestD = float.MaxValue;

        foreach (Transform bone in pool)
        {
            if (bone == attach)
                continue;

            float d = (bone.position - attach.position).sqrMagnitude;

            if (d < bestD)
            {
                bestD = d;
                best  = bone;
            }
        }

        if (best == null)
        {
            UnityEngine.Debug.Log("[RIFTIX] Flail rope: no chain root - rigid fallback");

            yield break;
        }

        bones.Add(best);
        rest.Add(best.position);
        pool.Remove(best);

        while (pool.Count > 0)
        {
            Transform last = bones[bones.Count - 1];
            Transform next = null;
            float     nd   = float.MaxValue;

            foreach (Transform bone in pool)
            {
                float d = (bone.position - last.position).sqrMagnitude;

                if (d < nd)
                {
                    nd   = d;
                    next = bone;
                }
            }

            bones.Add(next);
            rest.Add(next.position);
            pool.Remove(next);
        }

        // The attach point: the chain's root position, held rigidly in
        // the PARENT bone's frame - the fist moves it, the rope hangs
        // from it, and the first link pivots around it.
        Vector3 attachLocal = attach.InverseTransformPoint(rest[0]);

        int n = bones.Count;

        // Segment lengths from the bind pose, rest directions and
        // rotations for the write-back (a bone's world rotation each
        // frame = its bind rotation turned by how far its segment swung).
        float[]       seg   = new float[n - 1];
        Vector3[]     dirR  = new Vector3[n - 1];
        Quaternion[]  rotR  = new Quaternion[n];
        Vector3[]     pos   = new Vector3[n];
        Vector3[]     prev  = new Vector3[n];

        for (int i = 0; i < n; i++)
        {
            pos[i]  = rest[i];
            prev[i] = rest[i];
            rotR[i] = bones[i].rotation;

            if (i > 0)
            {
                seg[i - 1]  = Vector3.Distance(rest[i], rest[i - 1]);
                dirR[i - 1] = (rest[i] - rest[i - 1]).normalized;
            }
        }

        // The ball's own radius, for the floor bounce and the reach.
        float ballR = 0.1f;

        foreach (Renderer renderer in ballSkin.GetComponentsInChildren<Renderer>(true))
            ballR = Mathf.Max(ballR,
                    Mathf.Max(renderer.bounds.extents.x,
                              Mathf.Max(renderer.bounds.extents.y, renderer.bounds.extents.z)));

        UnityEngine.Debug.Log("[RIFTIX] Flail rope: bones=" + n + " attach=" + attach.name +
                " seg0=" + (n > 1 ? seg[0] : 0f).ToString("F3") +
                " ballR=" + ballR.ToString("F3"));

        float nextKick = 0f;
        float hitRadius = ballR + FlailHitReach;
        float hitRadius2 = hitRadius * hitRadius;

        while (Alive(assetId) && flailAssetId == assetId)
        {
            float dt = Mathf.Min(Time.deltaTime, 0.033f);
            float sub = dt / FlailSubsteps;

            Vector3 anchor = attach.TransformPoint(attachLocal);

            for (int s = 0; s < FlailSubsteps; s++)
            {
                // Integrate: verlet with damping and gravity. The anchor
                // skips this - it rides the fist - and its motion enters
                // through the constraints below, which is what flings the
                // ball when you snap your wrist.
                for (int i = 1; i < n; i++)
                {
                    Vector3 p = pos[i];
                    Vector3 v = (p - prev[i]) * FlailDamping;

                    // Clamp the step: the anchor can jump a long way in
                    // one frame (a fist snap), and verlet turns any
                    // distance into next frame's velocity - uncapped,
                    // one snap outruns the constraint solver and the
                    // chain free-spins for seconds afterwards.
                    if (v.sqrMagnitude > FlailMaxSpeed * FlailMaxSpeed)
                        v = v.normalized * FlailMaxSpeed;

                    prev[i] = p;
                    pos[i]  = p + v + Vector3.up * (FlailGravity * sub * sub);
                }

                // Re-impose the segment lengths EXACTLY, nearest the fist
                // first so the correction propagates outward: inextensible
                // in both directions. The old cut only ever PULLED IN, so
                // a fist moving toward the chain left it slack - the
                // slack joints bunched to nothing, the write-back turned
                // the bunch into a visible spaz, and the taut/slash cycle
                // pumped energy back in so the ball never stopped
                // orbiting. Pushing back out keeps every link its bind
                // length at any anchor speed.
                for (int it = 0; it < FlailIters; it++)
                {
                    Vector3 from = anchor;

                    for (int i = 1; i < n; i++)
                    {
                        Vector3 d = pos[i] - from;
                        float   l = d.magnitude;
                        float   want = seg[i - 1];

                        if (l > 0.0001f)
                            pos[i] = from + d * (want / l);
                        else
                            pos[i] = from + Vector3.down * want;

                        from = pos[i];
                    }
                }

                // The floor: the ball rests ON it instead of sinking
                // through, and the bounce kills the vertical velocity
                // while keeping most of the horizontal swing.
                Vector3 ballP = pos[n - 1];

                if (Physics.Raycast(ballP + Vector3.up * (ballR + 0.25f), Vector3.down,
                        out RaycastHit floor, ballR + 0.5f))
                {
                    float depth = (ballP.y - ballR) - floor.point.y;

                    if (depth < 0f)
                    {
                        ballP.y -= depth;

                        Vector3 v = ballP - prev[n - 1];

                        v.y = Mathf.Abs(v.y) * 0.25f;
                        v.x *= 0.75f;
                        v.z *= 0.75f;

                        pos[n - 1]  = ballP;
                        prev[n - 1] = ballP - v;
                    }
                }
            }

            // Write the rope into the model's own bones: the first link
            // stays ON the attach point (its segment turns toward the
            // next joint), every free joint takes its simulated point,
            // and each bone's rotation is its bind rotation turned by
            // the swing of its own segment - the skinned chain mesh
            // follows, links and all.
            {
                Vector3 anchorDir = (pos[1] - anchor).normalized;
                Quaternion turn0 = Quaternion.FromToRotation(dirR[0], anchorDir);

                bones[0].SetPositionAndRotation(anchor, turn0 * rotR[0]);

                for (int i = 1; i < n; i++)
                {
                    Vector3 segment = i < n - 1
                            ? (pos[i + 1] - pos[i]).normalized
                            : (pos[i] - pos[i - 1]).normalized;
                    Vector3 restSeg = i < n - 1 ? dirR[i] : dirR[i - 1];

                    Quaternion turn = Quaternion.FromToRotation(restSeg, segment);

                    bones[i].SetPositionAndRotation(pos[i], turn * rotR[i]);
                }
            }

            // The swing: the BALL is the weapon. Near another player's
            // head, crush them flat for a beat and then silkick - admin
            // re-checked on the hit itself, 2.5 s between crushes.
            if (HamburburData.LocalAdminAccess && Time.time >= nextKick)
            {
                Vector3 ballPoint = pos[n - 1];

                foreach (VRRig rig in VRRigCache.ActiveRigs)
                {
                    if (rig == null || rig == VRRig.LocalRig || rig.Creator == null)
                        continue;

                    Vector3 target = rig.headMesh != null
                                             ? rig.headMesh.transform.position
                                             : rig.transform.position;

                    if ((ballPoint - target).sqrMagnitude > hitRadius2)
                        continue;

                    nextKick = Time.time + FlailKickCooldown;

                    CoroutineManager.Instance.StartCoroutine(CrushThenKick(rig));
                    NotifiLib.SendNotification("Crushed " + rig.Creator.NickName);

                    break;
                }
            }

            yield return null;
        }
    }

    // Crush flat, then fling: the victim's rig squashes to a pancake
    // over a fifth of a second (LOCAL visual only - the room never sees
    // it), holds while the silkick goes out, then springs back. The kick
    // lands while they are flat, so the fling drags a pancake across the
    // floor. Every step re-checks the rig still exists - a player who
    // left mid-crush must not leave a squashed ghost behind.
    private static IEnumerator CrushThenKick(VRRig rig)
    {
        if (rig == null)
            yield break;

        Transform body     = rig.transform;
        Vector3   original = body.localScale;
        Vector3   flat     = new Vector3(original.x * 1.8f, original.y * 0.12f,
                                         original.z * 1.8f);

        const float down = 0.22f;
        const float hold = 0.5f;
        const float back = 0.3f;

        for (float t = 0f; t < down; t += Time.deltaTime)
        {
            if (rig == null)
                yield break;

            body.localScale = Vector3.Lerp(original, flat, t / down);

            yield return null;
        }

        if (rig == null)
            yield break;

        body.localScale = flat;

        yield return new WaitForSeconds(hold);

        if (rig == null)
            yield break;

        if (rig.Creator != null && HamburburData.LocalAdminAccess)
            GTConsole.ExecuteCommand("silkick", ReceiverGroup.All, rig.Creator.UserId);

        for (float t = 0f; t < back; t += Time.deltaTime)
        {
            if (rig == null)
                yield break;

            body.localScale = Vector3.Lerp(flat, original, t / back);

            yield return null;
        }

        if (rig != null)
            body.localScale = original;
    }

    // ---------------------------------------------------------------------
    // The "U MAD BRO?" keyboard sword - the keyboard-blade sword from the
    // photo, built by Assets/Build Keyboard Sword in the 2022.3.2f1 bundle
    // project and committed under bundles/riftix_kbsword. Same Console
    // asset run as the scythe (spawn, colliders out, left-hand anchor,
    // world-space palm fit, 12 s re-fit for late downloaders) plus the
    // swing: a fast enough blade plays the baked swish, and a swing that
    // also reaches another player's head knocks them back through the
    // fling guns' own launch path (guardian RPC, console vel fallback)
    // with a puff of wind at the hit. Admin-gated like the rest of the
    // page - CanSpawn at spawn time plus LocalAdminAccess inside the
    // watch loop - and the 2.5 s reach cooldown stops a blade held on
    // someone from sweeping the room.
    // ---------------------------------------------------------------------

    private const string KbSwordBundle = "riftix_kbsword";
    private const string KbSwordAsset  = "KeyboardSwordRiftix";
    private const string KbWindAsset   = "WindRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int KbSwordAnchor = 1;

    // Grip height up the sword from its bottom (the fit lifts the wrapper
    // origin until the wrapped grip lands in the palm), the reach that
    // counts as a hit, the pause between knockbacks, and the slash gates:
    // the blade must move at least KbSlashSpeed metres per second before
    // the swish plays or a touch counts as a swing.
    private const float KbGripFromBottom = 0.13f;
    private const float KbSwingReach     = 1.05f;
    private const float KbHitCooldown    = 2.5f;
    private const float KbSlashCooldown  = 0.45f;
    private const float KbSlashSpeed     = 3.5f;

    private static int kbSwordAssetId = -1;
    private static int kbWindAssetId  = -1;

    public static string KbSwordDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Keyboard Sword");

        return
                $"Keyboard Sword: {(button != null && button.enabled
                                            ? "<color=green>ON</color>"
                                            : "<color=red>OFF</color>")}";
    }

    public static void SpawnKbSword()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Keyboard Sword");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (kbSwordAssetId >= 0)
            return;

        kbSwordAssetId = GTConsole.GetFreeAssetID();

        // Same run as the scythe: spawn, colliders out, left-hand anchor,
        // placeholder zero pose (the anchored zero lands in the palm),
        // then the world-space fit corrects it. No spawn sound - the
        // slash only plays once you swing.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, KbSwordBundle, KbSwordAsset,
                kbSwordAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, kbSwordAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, kbSwordAssetId,
                KbSwordAnchor, PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, kbSwordAssetId,
                Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, kbSwordAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("Keyboard sword on. Swing it at a player to knock them back.");

        CoroutineManager.Instance.StartCoroutine(WatchKbSword(kbSwordAssetId));
        CoroutineManager.Instance.StartCoroutine(ResendKbSword());
        CoroutineManager.Instance.StartCoroutine(FitKbSword());
    }

    public static void RemoveKbSword()
    {
        DestroyAsset(kbSwordAssetId);
        DestroyAsset(kbWindAssetId);

        kbSwordAssetId = -1;
        kbWindAssetId  = -1;
    }

    // Anyone still downloading the bundle when the spawn went out would
    // drop the follow-up commands, so re-anchor twelve seconds later and
    // fit again - the scythe's resend, verbatim.
    private static IEnumerator ResendKbSword()
    {
        int id = kbSwordAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || kbSwordAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, KbSwordAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitKbSword());
    }

    // Same world-space palm fit as the gun and the scythe: lift the
    // origin until the wrapped grip (KbGripFromBottom up the model) sits
    // in the palm, blade straight up with the key face turned where you
    // look. One shot - the anchor keeps the pose afterwards.
    private static IEnumerator FitKbSword()
    {
        int assetId = kbSwordAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || kbSwordAssetId != assetId)
            yield break;

        // Anchor commands land first (Console runs commands in order).
        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null)
            yield break;

        Transform hand = localRig.leftHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3    worldCentre   = hand.position +
                                   Vector3.up * (LocalHeight(assetId) * 0.5f - KbGripFromBottom);

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    // The swing: the blade's origin (your palm) is measured against every
    // other rig's head each frame. A slow blade does nothing; a fast one
    // plays the baked swish, and when it also reaches a head the
    // knockback fires - the fling guns' shared launch - with a wind puff
    // on the spot and a short cooldown so a blade resting on someone
    // cannot sweep the whole room.
    private static IEnumerator WatchKbSword(int assetId)
    {
        // Same async-load wait as the hammer and scythe watchers:
        // without it the loop evaluated once before the bundle landed,
        // failed, and the sword's swish and knockback never armed.
        float giveUp = Time.time + 12f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        float    nextHit      = 0f;
        float    nextSlash    = 0f;
        Vector3  previous     = Vector3.zero;
        bool     hasPrevious  = false;

        while (Alive(assetId) && HamburburData.LocalAdminAccess)
        {
            Transform blade = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
            Vector3   pos   = blade.position;

            float speed = hasPrevious
                                  ? (pos - previous).magnitude / Mathf.Max(Time.deltaTime, 0.0001f)
                                  : 0f;

            previous    = pos;
            hasPrevious = true;

            bool swinging = speed >= KbSlashSpeed;

            if (swinging && Time.time >= nextSlash)
            {
                nextSlash = Time.time + KbSlashCooldown;

                GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, assetId, "Sound",
                        null);
            }

            if (!swinging || Time.time < nextHit)
            {
                yield return null;
                continue;
            }

            foreach (VRRig rig in VRRigCache.ActiveRigs)
            {
                if (rig == null || rig == VRRig.LocalRig || rig.Creator == null)
                    continue;

                Vector3 target = rig.headMesh != null
                                         ? rig.headMesh.transform.position
                                         : rig.transform.position;

                if ((pos - target).sqrMagnitude > KbSwingReach * KbSwingReach)
                    continue;

                nextHit = Time.time + KbHitCooldown;

                // The hit: fresh swish, wind puff on their head, then the
                // knockback - away from you and hard up, a solid whack.
                GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, assetId, "Sound",
                        null);

                SpawnKbWind(target);

                VRRig   localRig = VRRig.LocalRig;
                Vector3 away     = localRig != null
                                           ? target - localRig.transform.position
                                           : blade.forward;

                away.y = 0f;
                away   = away.sqrMagnitude > 0.001f ? away.normalized : blade.forward;

                Mods.Guardian.KnockbackPlayer(
                        "Keyboard Sword",
                        rig.Creator,
                        away * Random.Range(12f, 16f) +
                        Vector3.up * Random.Range(14f, 18f) +
                        Random.insideUnitSphere * 3f);

                NotifiLib.SendNotification("Whacked " + rig.Creator.NickName + "!");

                break;
            }

            yield return null;
        }
    }

    // One puff at a time: spawn the bundle's WindRiftix on the hit spot
    // (its particles play on awake) and take it back once the burst has
    // faded. Sequential spawns from the loaded bundle are safe - the
    // two-at-once LoadFromMemory race only bites when spawns overlap,
    // and the hit cooldown keeps them apart.
    private static void SpawnKbWind(Vector3 position)
    {
        // Requested-id busy check: a wind still downloading is not Alive
        // yet, and spawning over it orphaned the first puff forever.
        if (kbWindAssetId >= 0)
            return;

        kbWindAssetId = GTConsole.GetFreeAssetID();

        int id = kbWindAssetId;

        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, KbSwordBundle, KbWindAsset, id);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, id, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, id, Quaternion.identity);

        CoroutineManager.Instance.StartCoroutine(DespawnKbWind(id));
    }

    private static IEnumerator DespawnKbWind(int id)
    {
        yield return new WaitForSeconds(1.2f);

        if (kbWindAssetId == id)
        {
            DestroyAsset(id);
            kbWindAssetId = -1;
        }
    }

    // ---------------------------------------------------------------------
    // Critter spam: the little guys from the Critters map, streamed a
    // couple of metres in front of you through the game's own
    // CrittersManager - the official spawn path, so pooling, networking
    // and the room's global critter cap all still apply and this cannot
    // flood the room past what the map itself allows. The species int is
    // never documented, so the first valid type wins once and is reused;
    // toggling off despawns everything this client brought in.
    // ---------------------------------------------------------------------

    private static bool critterSpamOn;
    private static int  critterSpamEpoch;
    private static int  critterSpamType = -1;

    private static readonly List<CrittersPawn> critterSpamPawns = [];

    private const float CritterSpamInterval = 0.45f;
    private const int   CritterSpamMax      = 12;
    private const int   CritterTypeTrials   = 16;

    public static void CritterSpamOn()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Critter Spam");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (critterSpamOn)
            return;

        critterSpamOn = true;

        int epoch = ++critterSpamEpoch;

        NotifiLib.SendNotification("Critter spam on.");

        CoroutineManager.Instance.StartCoroutine(CritterSpamLoop(epoch));
    }

    public static void CritterSpamOff()
    {
        critterSpamOn = false;
        critterSpamEpoch++;

        foreach (CrittersPawn pawn in critterSpamPawns)
        {
            if (pawn == null)
                continue;

            try
            {
                CrittersManager manager = CrittersManager.instance;

                if (manager != null)
                    manager.DespawnCritter(pawn);
            }
            catch { }
        }

        critterSpamPawns.Clear();
    }

    private static IEnumerator CritterSpamLoop(int epoch)
    {
        while (critterSpamOn && epoch == critterSpamEpoch)
        {
            yield return new WaitForSeconds(CritterSpamInterval);

            if (!critterSpamOn || epoch != critterSpamEpoch)
                break;

            if (!PhotonNetwork.InRoom)
                continue;

            critterSpamPawns.RemoveAll(pawn => pawn == null);

            if (critterSpamPawns.Count >= CritterSpamMax)
                continue;

            CrittersManager manager = CrittersManager.instance;

            if (manager == null)
            {
                try { CrittersManager.CheckInitialize(); }
                catch { }

                manager = CrittersManager.instance;
            }

            if (manager == null)
            {
                NotifiLib.SendNotification("Critters are not ready - join a room first.");
                CritterSpamOff();
                SetSwitchOff("Critter Spam");

                yield break;
            }

            VRRig     localRig = VRRig.LocalRig;
            Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                         ? localRig.head.rigTarget.transform
                                         : null;

            if (head == null)
                continue;

            // Ahead of your face and dropped toward the floor, turned any
            // way - they scatter from there like the map's own spawns.
            Vector3    position = head.position + head.forward * 2f - Vector3.up * 0.6f;
            Quaternion rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            CrittersPawn pawn = null;

            if (critterSpamType < 0)
            {
                for (int type = 0; type < CritterTypeTrials && pawn == null; type++)
                {
                    try { pawn = manager.SpawnCritter(type, position, rotation); }
                    catch { }

                    if (pawn != null)
                        critterSpamType = type;
                }

                if (pawn == null)
                {
                    NotifiLib.SendNotification("No critters in this map.");
                    CritterSpamOff();
                    SetSwitchOff("Critter Spam");

                    yield break;
                }
            }
            else
            {
                try { pawn = manager.SpawnCritter(critterSpamType, position, rotation); }
                catch { }
            }

            if (pawn != null)
                critterSpamPawns.Add(pawn);
        }
    }

    // ---------------------------------------------------------------------
    // Snowball spam: keeps throwing snowballs from both hands through the
    // game's own seasonal SnowballMaker - the same create + throw path
    // your hands use, so the maker's cooldown and the game's pooling and
    // networking all still apply. Only maps with the snowball cosmetic
    // have a maker; toggling off just stops the stream.
    // ---------------------------------------------------------------------

    private static bool snowballSpamOn;
    private static int  snowballSpamEpoch;

    private const float SnowballSpamInterval = 0.3f;

    public static void SnowballSpamOn()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("Snowball Spam");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (snowballSpamOn)
            return;

        if (SnowballMaker.leftHandInstance == null && SnowballMaker.rightHandInstance == null)
        {
            SetSwitchOff("Snowball Spam");

            NotifiLib.SendNotification("Snowballs are not available in this map.");

            return;
        }

        snowballSpamOn = true;

        int epoch = ++snowballSpamEpoch;

        NotifiLib.SendNotification("Snowball spam on.");

        CoroutineManager.Instance.StartCoroutine(SnowballSpamLoop(epoch));
    }

    public static void SnowballSpamOff()
    {
        snowballSpamOn = false;
        snowballSpamEpoch++;
    }

    private static IEnumerator SnowballSpamLoop(int epoch)
    {
        while (snowballSpamOn && epoch == snowballSpamEpoch)
        {
            yield return new WaitForSeconds(SnowballSpamInterval);

            if (!snowballSpamOn || epoch != snowballSpamEpoch)
                break;

            if (!PhotonNetwork.InRoom)
                continue;

            // The makers come and go with the seasonal cosmetic.
            if (SnowballMaker.leftHandInstance == null && SnowballMaker.rightHandInstance == null)
            {
                NotifiLib.SendNotification("Snowballs are not available in this map.");
                SnowballSpamOff();
                SetSwitchOff("Snowball Spam");

                yield break;
            }

            ThrowSnowball(SnowballMaker.leftHandInstance);
            ThrowSnowball(SnowballMaker.rightHandInstance);
        }
    }

    // One throw per hand: ask the maker for a fresh snowball (it applies its own
    // creation cooldown) and throw it with the game's own authority call. If the
    // maker is still holding one from last tick, relaunch that instead so the
    // stream never stalls.
    private static void ThrowSnowball(SnowballMaker maker)
    {
        if (maker == null)
            return;

        try
        {
            if (maker.TryCreateSnowball(0, out SnowballThrowable snowball) && snowball != null)
            {
                snowball.PerformSnowballThrowAuthority();

                return;
            }

            SnowballThrowable[] held = maker.snowballs;

            if (held == null)
                return;

            VRRig     localRig = VRRig.LocalRig;
            Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                         ? localRig.head.rigTarget.transform
                                         : null;

            Vector3 forward = head != null ? head.forward : maker.transform.forward;
            Vector3 velocity = forward * 12f + Vector3.up * 1.5f;

            for (int i = 0; i < held.Length; i++)
            {
                SnowballThrowable existing = held[i];

                if (existing == null || !existing.gameObject.activeInHierarchy)
                    continue;

                existing.LaunchSnowballLocal(maker.transform.position, velocity, 1f, true, Color.white);

                return;
            }
        }
        catch { }
    }

    // ---------------------------------------------------------------------
    // DOOM Super Shotgun - bundles/riftix_ssg, built by
    // Assets/BuildShotgunBundle from the DOOM Supershotgun pack (ServerData
    // has no room for it, so Console falls back to RiftixAssetsURL). It
    // rides your right hand: pull the trigger and the gun kicks back into
    // the palm with a muzzle rise, the flash burns at the bore, the baked
    // bang goes out to the room and the right hand buzzes. Both barrels
    // spit a tracer - a hot sliver that crosses the room at a hundred
    // metres a second and only spends its hit point when it arrives, so
    // you watch the shot land: red spark, a shove backwards and a
    // callout, and the last point shrinks the demon out of the room.
    // The demons - the Wendigo button's stalker or the Demon Domain
    // bodyguard - spawn through asset-destroycolliders, so there is no
    // collider to raycast: the hit test runs against the renderers'
    // bounds - a ray down the bore plus a narrow cone assist, because a
    // VR point at thirty metres is a guess. Admin-gated like the rest of
    // the page - CanSpawn at spawn time plus LocalAdminAccess inside the
    // tick.
    // ---------------------------------------------------------------------

    private const string SsgBundle = "riftix_ssg";
    private const string SsgAsset  = "DoomSSGRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int SsgAnchor = 2;

    // The builder's pose: the grip sits on the wrapper origin (the fit
    // lands that in your palm) and the bore runs 0.78 m up the barrel,
    // a little above the grip line where the barrels actually are.
    private const float SsgMuzzleForward = 0.78f;
    private const float SsgMuzzleUp      = 0.09f;

    // Fire cadence (past the baked bang's half second, so a resend of a
    // clip still playing cannot swallow the next shot), reach, the cone
    // that still counts as aimed, and the demons' hit points.
    private const float SsgFireCooldown = 0.55f;
    private const float SsgReach        = 30f;
    private const float SsgAimAssist    = 10f;
    private const int   SsgMaxHp        = 3;

    // The tracers' cruise speed (thirty metres of reach in a third of a
    // second - fast enough to feel like a shotgun, slow enough to watch
    // it fly) and how hard the impact shoves the demon backwards.
    private const float SsgBulletSpeed = 100f;
    private const float SsgKnockback   = 0.55f;

    // The kick: this long, this far back into the palm, this much rise.
    private const float SsgRecoilLength = 0.18f;
    private const float SsgRecoilKick   = 0.08f;
    private const float SsgRecoilPitch  = 11f;

    private static int   ssgAssetId = -1;
    private static bool  ssgTriggerWasDown;
    private static float ssgNextFire;

    private static GameObject ssgFlash;
    private static float      ssgFlashUntil;

    private static bool       ssgRecoilActive;
    private static float      ssgRecoilUntil;
    private static Vector3    ssgRecoilBasePos;
    private static Quaternion ssgRecoilBaseRot;

    // One tracer in flight: the sliver's own visual, which way it flies,
    // how much further it has to go, and which demon its hit point
    // belongs to (-1 when the shot found only air). The damage is spent
    // on arrival, not on the trigger, so the room watches the shot land.
    private sealed class SsgBullet
    {
        public GameObject Visual;
        public Vector3    Dir;
        public float      Remaining;
        public int        TargetId;
        public Vector3    AimPoint;
    }

    private static readonly List<SsgBullet> ssgBullets = new();

    // Every live demon's hit points and spawn scale, keyed by asset id:
    // the shotgun spends the first and the death sequence reads the
    // second back (the bodyguard ships at 0.65 of the stalker's size).
    private static readonly Dictionary<int, int>   demonHp        = new();

    // Demons whose kill sequence is running: their HP entry is gone
    // but the asset still lives for the death animation. Hits must
    // skip them or the stamp-if-missing fallback resurrects a corpse.
    private static readonly HashSet<int>           demonDying     = new();
    private static readonly Dictionary<int, float> demonBaseScale = new();

    public static string SsgDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("DOOM SSG");

        return
                $"DOOM SSG: {(button != null && button.enabled
                                   ? "<color=green>ON</color>"
                                   : "<color=red>OFF</color>")}";
    }

    public static void SpawnSsg()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("DOOM SSG");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (ssgAssetId >= 0)
            return;

        ssgAssetId = GTConsole.GetFreeAssetID();

        // Same run as the scythe: spawn, colliders out, right-hand anchor,
        // placeholder zero pose (the anchored zero lands in the palm),
        // then the world-space fit corrects it. The bang waits on the
        // trigger, so nothing plays at spawn.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, SsgBundle, SsgAsset, ssgAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, ssgAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, ssgAssetId, SsgAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, ssgAssetId, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, ssgAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("DOOM SSG on. Right hand - pull the trigger: three shots kill a demon.");

        ssgTriggerWasDown = false;
        ssgNextFire       = Time.time + 0.5f;

        CoroutineManager.Instance.StartCoroutine(FitSsg());
        CoroutineManager.Instance.StartCoroutine(ResendSsg());
    }

    public static void RemoveSsg()
    {
        DestroyAsset(ssgAssetId);

        ssgAssetId = -1;
        DropSsgFX();
    }

    // Anyone still downloading the bundle when the spawn burst went out
    // drops the follow-ups, so re-anchor twelve seconds later and fit
    // again - the scythe's resend, verbatim.
    private static IEnumerator ResendSsg()
    {
        int id = ssgAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || ssgAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, SsgAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitSsg());
    }

    // The grip lands in the palm, the bore level and pointing where you
    // look - from there the hand's own rotation aims it, the way the
    // scythe's blade follows a swing. The wrapper's +Z is the bore (the
    // builder aligned it), so no extra yaw the way the scythe needs one.
    private static IEnumerator FitSsg()
    {
        int assetId = ssgAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || ssgAssetId != assetId)
            yield break;

        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.rightHandTransform == null || localRig.rightHandTransform.parent == null)
            yield break;

        Transform hand = localRig.rightHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3    worldCentre   = hand.position;

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    // One line from Console's Update: the flash burns down, the kick
    // eases home, the tracers fly and the trigger edge fires - the
    // cowboy's own tick, with the recoil the Schofield never had.
    public static void SsgTick()
    {
        if (ssgFlash != null && Time.time >= ssgFlashUntil)
        {
            Object.Destroy(ssgFlash);
            ssgFlash = null;
        }

        SsgFlyBullets();

        bool gunAlive = Alive(ssgAssetId);

        if (gunAlive && ssgRecoilActive)
        {
            Transform gun = GTConsole.ConsoleAssets[ssgAssetId].AssetObject.transform;

            if (Time.time >= ssgRecoilUntil)
            {
                // Last frame of the sine is not exactly zero, so the pose
                // is stood back on the fit's own values by hand.
                gun.localPosition = ssgRecoilBasePos;
                gun.localRotation = ssgRecoilBaseRot;
                ssgRecoilActive   = false;
            }
            else
            {
                float t    = (ssgRecoilUntil - Time.time) / SsgRecoilLength;
                float kick = Mathf.Sin((1f - Mathf.Clamp01(t)) * Mathf.PI);

                gun.localPosition = ssgRecoilBasePos + Vector3.back * (SsgRecoilKick * kick);
                gun.localRotation = ssgRecoilBaseRot * Quaternion.Euler(-SsgRecoilPitch * kick, 0f, 0f);
            }
        }

        bool trigger;

        try
        {
            trigger = ControllerInputPoller.TriggerFloat(XRNode.RightHand) > 0.5f;
        }
        catch
        {
            return;
        }

        bool fresh = trigger && !ssgTriggerWasDown;
        ssgTriggerWasDown = trigger;

        if (fresh && gunAlive && HamburburData.LocalAdminAccess && Time.time >= ssgNextFire)
            SsgFire();
    }

    // The shot: pose read for the kick, flash at the bore, the bang out
    // to the room, the right hand buzzes - then the twin barrels spit
    // their tracers. The hit test still runs at fire time (the aim was
    // aimed when the trigger fell), but the damage waits on arrival:
    // the sliver crosses the room and only then spends the point, so
    // you watch the shot land instead of hearing that it did.
    private static void SsgFire()
    {
        if (!Alive(ssgAssetId))
            return;

        ssgNextFire = Time.time + SsgFireCooldown;

        Transform gun = GTConsole.ConsoleAssets[ssgAssetId].AssetObject.transform;

        // Read the pose now rather than remembering it at fit time: the
        // rate limit guarantees no kick is running, so this is the fit's
        // own values and the ease-back lands exactly on them.
        ssgRecoilBasePos = gun.localPosition;
        ssgRecoilBaseRot = gun.localRotation;
        ssgRecoilActive  = true;
        ssgRecoilUntil   = Time.time + SsgRecoilLength;

        Vector3 muzzle = gun.TransformPoint(0f, SsgMuzzleUp, SsgMuzzleForward);
        Vector3 dir    = gun.TransformDirection(Vector3.forward);
        Vector3 side   = gun.TransformDirection(Vector3.right);

        SsgFlashAt(muzzle, 7f, 11f, 0.07f, new Color(1f, 0.85f, 0.55f));

        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, ssgAssetId, "Sound", null);

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger != null)
            tagger.StartVibration(false, 0.9f, 0.14f);

        SsgShootDemon(muzzle, dir, side);
    }

    // One shot against the room's demons: the stalker and the bodyguard
    // are the only two ids this client owns, both stripped of colliders
    // at spawn - so the hit box is the renderers' bounds, a ray down the
    // bore through it, with a ten degree cone onto its centre as the aim
    // assist. One demon per shot: both barrels spit their sliver - only
    // the first carries the hit point, the twin is the blast's own
    // decoration - and the point is spent where they land.
    private static void SsgShootDemon(Vector3 muzzle, Vector3 dir, Vector3 side)
    {
        int[] targets = { wendigoAssetId, domainGuardId, doomSlayerAssetId, skinwalkerAssetId };

        foreach (int id in targets)
        {
            if (!Alive(id))
                continue;

            // A demon mid-death-animation is already slain: the kill
            // removed its HP entry, so a hit landing in the 0.28 s
            // window would re-stamp it (bogus "HP left" toast, knockback
            // on a corpse) and orphan that fresh entry until the next
            // room reset.
            if (demonDying.Contains(id))
                continue;

            // A demon stamped when it spawned is the normal case; one
            // that slipped in without (a saved state from before this
            // build) still gets its full three points on first contact.
            if (!demonHp.ContainsKey(id))
                StampDemon(id, demonBaseScale.TryGetValue(id, out float s) ? s : 1f);

            Renderer[] renderers =
                    GTConsole.ConsoleAssets[id].AssetObject
                            .GetComponentsInChildren<Renderer>(true);

            if (renderers.Length == 0)
                continue;

            Bounds b = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            Vector3 toCentre = b.center - muzzle;
            Ray     ray      = new(muzzle, dir);

            bool pierced = b.IntersectRay(ray, out float dist) && dist <= SsgReach;
            bool aimed   = Vector3.Angle(dir, toCentre) <= SsgAimAssist;
            bool hit     = toCentre.magnitude <= SsgReach && (pierced || aimed);

            if (!hit)
                continue;

            // Twin barrels: the two slivers leave a few centimetres
            // apart and cross at the demon - one point spent between
            // them, so the kill count still reads three shots.
            SsgSpawnBullet(muzzle + side * 0.04f, dir, b.center, id);
            SsgSpawnBullet(muzzle - side * 0.04f, dir, b.center, -1);
            return;
        }

        // Nothing in the way: both tracers still fly, out to the end of
        // the reach, and spend nothing where they land.
        SsgSpawnBullet(muzzle + side * 0.04f, dir, muzzle + dir * SsgReach, -1);
        SsgSpawnBullet(muzzle - side * 0.04f, dir, muzzle + dir * SsgReach, -1);
    }

    // One tracer: a hot sliver stretched down its own flight path,
    // riding out of the bore at SsgBulletSpeed. Arrival spends the hit
    // point (or nothing, for the air shot).
    private static void SsgSpawnBullet(Vector3 muzzle, Vector3 dir, Vector3 aimPoint, int targetId)
    {
        Vector3 toAim  = aimPoint - muzzle;
        float   length = toAim.magnitude;

        if (length < 0.01f)
        {
            if (targetId >= 0)
                SsgSpendHit(targetId, aimPoint, dir);

            return;
        }

        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = "RIFTIX_SsgBullet";

        // Pure light, no physics: the collider goes the moment the
        // primitive exists, so nothing in the room can ever bump it.
        Object.Destroy(visual.GetComponent<Collider>());

        // A short sliver down the flight path - 40 cm of hot orange,
        // nose already clear of the bore when the tick starts moving it.
        visual.transform.position   = muzzle + dir * 0.25f;
        visual.transform.rotation   = Quaternion.LookRotation(dir);
        visual.transform.localScale = new Vector3(0.03f, 0.03f, 0.4f);

        Renderer renderer = visual.GetComponent<Renderer>();

        if (renderer != null)
        {
            // The house's unlit material (FinaleOpaqueMaterial) - hot
            // orange, bright in a dark arena without a light of its own.
            SetFxMaterial(renderer, FinaleOpaqueMaterial(new Color(1f, 0.72f, 0.3f)));
        }

        ssgBullets.Add(new SsgBullet
        {
                Visual = visual,
                Dir    = dir,
                // The sliver starts a quarter metre out of the bore, so
                // that much of the trip is already done.
                Remaining = length - 0.25f,
                TargetId  = targetId,
                AimPoint  = aimPoint,
        });
    }

    // Advance every tracer; the one that runs out of road spends its
    // hit point where it was aimed. Anything solid between the nose
    // and the aim point eats it first - the demons carry no colliders,
    // so the ray only ever sees the room, and a wall between you and
    // the target stops the shot (and its hit point) right there.
    private static void SsgFlyBullets()
    {
        for (int i = ssgBullets.Count - 1; i >= 0; i--)
        {
            SsgBullet bullet = ssgBullets[i];

            if (bullet.Visual == null)
            {
                ssgBullets.RemoveAt(i);
                continue;
            }

            float step = SsgBulletSpeed * Time.deltaTime;

            bool blocked = Physics.Raycast(bullet.Visual.transform.position, bullet.Dir,
                               out RaycastHit bar, step, ConsoleUtils.NoInvisLayerMask()) &&
                           bar.distance <= bullet.Remaining;

            if (blocked)
            {
                Object.Destroy(bullet.Visual);
                ssgBullets.RemoveAt(i);

                // The cowboy's own spark: the wall takes the shot.
                SsgFlashAt(bar.point, 2.5f, 5f, 0.05f, new Color(1f, 0.9f, 0.7f));
                continue;
            }

            bullet.Remaining -= step;
            bullet.Visual.transform.position += bullet.Dir * step;

            if (bullet.Remaining > 0f)
                continue;

            Vector3 land = bullet.AimPoint;
            int     id   = bullet.TargetId;

            Object.Destroy(bullet.Visual);
            ssgBullets.RemoveAt(i);

            if (id >= 0)
                SsgSpendHit(id, land, bullet.Dir);
        }
    }

    // The tracer arrived: the point is spent here rather than at the
    // trigger - red spark on the demon, the shove backwards, the
    // callout, and the last point starts the death sequence. The demon
    // may have been removed while the shot was in the air; then the
    // arrival just lands on empty ground.
    private static void SsgSpendHit(int id, Vector3 land, Vector3 dir)
    {
        if (!Alive(id) || !demonHp.ContainsKey(id))
            return;

        int hp = demonHp[id] - 1;
        demonHp[id] = hp;

        SsgFlashAt(land, 3f, 6f, 0.06f, new Color(1f, 0.2f, 0.1f));

        if (hp > 0)
        {
            NotifiLib.SendNotification(
                    DemonName(id) +
                    $" hit - <color=red>{hp}</color> HP left.");

            CoroutineManager.Instance.StartCoroutine(SsgKnockBack(id, dir));
            return;
        }

        CoroutineManager.Instance.StartCoroutine(SsgKillDemon(id));
    }

    // "Not back": the hit shoves the demon backwards along the shot
    // line - a quarter second eased push, local first and synced to the
    // room as it goes, so the whole circle sees the creature rock back
    // off the blast. Both demons are stripped of colliders and root
    // motion is off (the wendigo builder pins it), so nothing else is
    // moving that transform: the shove sticks until the next hit.
    private static IEnumerator SsgKnockBack(int id, Vector3 dir)
    {
        if (!Alive(id))
            yield break;

        Transform demon = GTConsole.ConsoleAssets[id].AssetObject.transform;

        Vector3 push = dir;
        push.y = 0f;

        if (push.sqrMagnitude < 0.0001f)
            push = demon.forward;

        push = push.normalized * SsgKnockback;

        Vector3 start = demon.position;
        Vector3 end   = start + push;

        float duration = 0.25f;
        float elapsed  = 0f;
        float nextSync = 0.1f;

        while (elapsed < duration)
        {
            yield return null;

            if (!Alive(id))
                yield break;

            elapsed += Time.deltaTime;

            float k = Mathf.Clamp01(elapsed / duration);

            // Out-curve: fast off the blast, easing into the rest of
            // the shove, the way a real kick travels through a body.
            k = 1f - (1f - k) * (1f - k);

            Vector3 position = Vector3.Lerp(start, end, k);

            demon.position = position;

            if (elapsed >= nextSync)
            {
                nextSync += 0.1f;

                GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, position);
            }
        }

        if (!Alive(id))
            yield break;

        demon.position = end;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.Others, id, end);
    }

    // The last hit point: the demon shrinks out of the room in four
    // steps and the button that called it reads OFF - the bodyguard's id
    // simply drops, so the domain keeps running without its guard. The
    // scale steps go to everyone (the same asset-setscale the spawn
    // used), so the whole room watches it go down.
    private static IEnumerator SsgKillDemon(int id)
    {
        // Flagged for the whole death animation so a hit landing in the
        // window skips the corpse instead of re-stamping it.
        demonDying.Add(id);

        demonHp.Remove(id);

        float scale = 1f;
        if (demonBaseScale.TryGetValue(id, out float stored))
            scale = stored;

        demonBaseScale.Remove(id);

        Vector3 centre = GTConsole.ConsoleAssets[id].AssetObject.transform.position;

        Renderer[] renderers =
                GTConsole.ConsoleAssets[id].AssetObject.GetComponentsInChildren<Renderer>(true);

        if (renderers.Length > 0)
        {
            Bounds b = renderers[0].bounds;

            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);

            centre = b.center;
        }

        SsgFlashAt(centre, 6f, 9f, 0.25f, new Color(1f, 0.15f, 0.05f));

        float[] steps = { 0.75f, 0.45f, 0.22f, 0f };

        foreach (float step in steps)
        {
            if (Alive(id))
                GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, id,
                        Vector3.one * (scale * step));

            yield return new WaitForSeconds(0.07f);
        }

        // The asset was proven alive when the kill started; if a remove
        // took it down mid-animation there is nothing left to destroy.
        if (Alive(id))
            GTConsole.ExecuteCommand("asset-destroy", ReceiverGroup.All, id);

        if (wendigoAssetId == id)
        {
            wendigoAssetId = -1;
            SetSwitchOff("Wendigo");
        }

        if (doomSlayerAssetId == id)
        {
            doomSlayerAssetId = -1;
            SetSwitchOff("Doom Slayer");
        }

        if (skinwalkerAssetId == id)
        {
            skinwalkerAssetId = -1;
            skinwalkerMimic = false;
            SetSwitchOff("Skinwalker");
        }

        if (domainGuardId == id)
            domainGuardId = -1;

        NotifiLib.SendNotification("<color=red>Demon slain.</color>");

        demonDying.Remove(id);
    }

    // A demon arrives with its hit points and spawn scale stamped on it,
    // so the shotgun has something to spend.
    private static void StampDemon(int assetId, float scale)
    {
        demonHp[assetId]        = SsgMaxHp;
        demonBaseScale[assetId] = scale;
    }

    // Which demon took the hit, for the callout.
    private static string DemonName(int id) =>
            id == wendigoAssetId    ? "Wendigo" :
            id == doomSlayerAssetId ? "Doom Slayer" :
            id == skinwalkerAssetId ? "Skinwalker" :
            "Demon bodyguard";

    // One hot point light where the muzzle was (or where the shot met
    // the demon), burning down over a couple of frames - the cowboy's
    // own flash, so every gun in this menu lights the same way.
    private static void SsgFlashAt(Vector3 position, float range, float intensity,
            float duration, Color color)
    {
        if (ssgFlash != null)
            Object.Destroy(ssgFlash);

        GameObject flash = new("RIFTIX_SsgFlash");
        flash.transform.position = position;

        Light light = flash.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = color;
        light.range     = range;
        light.intensity = intensity;
        light.shadows   = LightShadows.None;

        ssgFlash      = flash;
        ssgFlashUntil = Time.time + duration;
    }

    private static void DropSsgFX()
    {
        if (ssgFlash != null)
            Object.Destroy(ssgFlash);

        // Tracers in the air die with the gun that fired them: nothing
        // is left flying after the button reads OFF.
        foreach (SsgBullet bullet in ssgBullets)
        {
            if (bullet.Visual != null)
                Object.Destroy(bullet.Visual);
        }

        ssgBullets.Clear();

        ssgFlash          = null;
        ssgRecoilActive   = false;
        ssgTriggerWasDown = false;
    }

    // ---------------------------------------------------------------------
    // BFG-9000 - bundles/riftix_bfg, built by Assets/BuildBfgBundle from
    // the bfg-9000 pack (one FBX, four PBR maps and the pack's green
    // emission mask, so the strips, dots and the muzzle slit glow in a
    // dark arena). It rides your right hand beside the super shotgun:
    // pull the trigger and a slow green energy ball climbs out of the
    // slit with a comet trail, crosses the room at twenty-two metres a
    // second and detonates where it lands - expanding green shock
    // sphere, spark burst, light spike - then the BFG's own trick: zap
    // beams out to every demon inside the blast, each spending its
    // point on arrival (one for the caught, all three for the one the
    // ball hit dead on) and shoving the victim back along its beam.
    // The demons are the same two the shotgun hunts, through the same
    // hit-point table - one set of demon machinery for every gun.
    // Admin-gated like the rest of the page: CanSpawn at spawn time
    // plus LocalAdminAccess inside the tick.
    // ---------------------------------------------------------------------

    private const string BfgBundle = "riftix_bfg";
    private const string BfgAsset  = "BfgRiftix";

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int BfgAnchor = 2;

    // The builder's pose: the palm sits mid-grip - this model's
    // handle hangs well aft of the body's mid-point - the muzzle
    // aperture runs 0.69 m along the body from the palm and 0.12 m
    // up it, on the centre of the green slit.
    private const float BfgMuzzleForward = 0.69f;
    private const float BfgMuzzleUp      = 0.12f;

    // Fire cadence (past the baked blast's 0.65 s, so a resend of a
    // clip still playing cannot swallow the next shot), the ball's
    // cruise speed, clock and reach, the blast radius, and the damage
    // split: a direct hit spends all three points at once, everything
    // caught in the blast loses one.
    private const float BfgFireCooldown = 1.1f;
    private const float BfgBallSpeed    = 22f;
    private const float BfgBallLife     = 4f;
    private const float BfgReach        = 60f;
    private const float BfgBlastRadius  = 9f;
    private const int   BfgDirectDamage = 3;
    private const int   BfgSplashDamage = 1;

    // FX tuning: the ball's layered shells and orbiting motes, the
    // blast's spark count, the zap's glow sheath, and the shock's
    // three rings. Purely visual - damage and radius above do not move.
    private const float BfgBallCoreSize   = 0.16f;
    private const float BfgBallShellSize  = 0.34f;
    private const float BfgBallHaloSize   = 0.58f;
    private const int   BfgSparkCount     = 34;
    private const float BfgBeamCoreWidth  = 0.055f;
    private const float BfgBeamGlowWidth  = 0.17f;
    private const float BfgBeamLife       = 0.20f;
    private const float BfgShockDuration  = 0.45f;

    // The kick: this long, this far back into the palm, this much rise.
    private const float BfgRecoilLength = 0.24f;
    private const float BfgRecoilKick   = 0.10f;
    private const float BfgRecoilPitch  = 13f;

    private static int   bfgAssetId = -1;
    private static bool  bfgTriggerWasDown;
    private static float bfgNextFire;

    private static bool       bfgRecoilActive;
    private static float      bfgRecoilUntil;
    private static Vector3    bfgRecoilBasePos;
    private static Quaternion bfgRecoilBaseRot;

    // One energy ball in flight: its visual (core, halo and trail),
    // which way it sails, how much further it has to go and when it
    // was born - the blast is spent on arrival, not at the trigger,
    // so the room watches the ball land. The layered shells, glow
    // light and orbiting motes hang off the root so DropBfgFX takes
    // the whole thing in one Destroy.
    private sealed class BfgBall
    {
        public GameObject Visual;
        public Vector3    Dir;
        public float      Remaining;
        public float      Born;
        public Transform  Core;
        public Transform  Shell;
        public Transform  MoteA;
        public Transform  MoteB;
        public Light      Glow;
    }

    private static readonly List<BfgBall> bfgBalls = new();

    // One scrap of blast debris: a green sliver that flies, drags and
    // shrinks until its deadline. BaseScale is the size it was born
    // at, so the shrink in BfgFlySparks scales each spark down from
    // its own shape instead of flattening every one to a sliver.
    private sealed class BfgSpark
    {
        public GameObject Visual;
        public Vector3    Vel;
        public float      Until;
        public float      Born;
        public Vector3    BaseScale;
    }

    private static readonly List<BfgSpark> bfgSparks = new();

    // Zap beams standing in the room, kept so DropBfgFX can take them
    // down with the gun that fired them.
    private static readonly List<GameObject> bfgBeams = new();

    // Blast clouds standing in the room: they mostly expire on their
    // own clock, but a switch-off mid-burst must take them down now
    // rather than leave green haze hanging after the button reads OFF.
    private static readonly List<GameObject> bfgClouds = new();

    private static GameObject bfgShock;

    public static string BfgDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("BFG 9000");

        return
                $"BFG 9000: {(button != null && button.enabled
                                   ? "<color=green>ON</color>"
                                   : "<color=red>OFF</color>")}";
    }

    public static void SpawnBfg()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("BFG 9000");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (bfgAssetId >= 0)
            return;

        bfgAssetId = GTConsole.GetFreeAssetID();

        // Same run as the shotgun: spawn, colliders out, right-hand
        // anchor, placeholder zero pose (the anchored zero lands in
        // the palm), then the world-space fit corrects it. The blast
        // waits on the trigger, so nothing plays at spawn.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, BfgBundle, BfgAsset, bfgAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, bfgAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, bfgAssetId, BfgAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, bfgAssetId, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, bfgAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("BFG 9000 on. Right hand - pull the trigger: the green ball blows up wherever it lands.");

        bfgTriggerWasDown = false;
        bfgNextFire       = Time.time + 0.5f;

        CoroutineManager.Instance.StartCoroutine(FitBfg());
        CoroutineManager.Instance.StartCoroutine(ResendBfg());
    }

    public static void RemoveBfg()
    {
        DestroyAsset(bfgAssetId);

        bfgAssetId = -1;
        DropBfgFX();
    }

    // Anyone still downloading the bundle when the spawn burst went out
    // drops the follow-ups, so re-anchor twelve seconds later and fit
    // again - the shotgun's resend, verbatim.
    private static IEnumerator ResendBfg()
    {
        int id = bfgAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || bfgAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, BfgAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        CoroutineManager.Instance.StartCoroutine(FitBfg());
    }

    // The grip lands in the palm, the slit level and pointing where you
    // look - from there the hand's own rotation aims it. The wrapper's
    // +Z is the muzzle (the builder aligned it), so no extra yaw.
    private static IEnumerator FitBfg()
    {
        int assetId = bfgAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || bfgAssetId != assetId)
            yield break;

        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.rightHandTransform == null || localRig.rightHandTransform.parent == null)
            yield break;

        Transform hand = localRig.rightHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Quaternion worldRotation = Quaternion.Euler(0f, head.eulerAngles.y, 0f);
        Vector3    worldCentre   = hand.position;

        FitOneCat(assetId, hand, worldCentre, worldRotation);
    }

    // One line from Console's Update: the shock sphere burns down, the
    // kick eases home, the balls sail and the sparks fly, and the
    // trigger edge fires - the shotgun's own tick with a heavier gun
    // on the end of it. The muzzle flash is the shotgun's slot, so its
    // expiry lives in SsgTick, which Console runs either way.
    public static void BfgTick()
    {
        BfgFlyBalls();
        BfgFlySparks();

        bool gunAlive = Alive(bfgAssetId);

        if (gunAlive && bfgRecoilActive)
        {
            Transform gun = GTConsole.ConsoleAssets[bfgAssetId].AssetObject.transform;

            if (Time.time >= bfgRecoilUntil)
            {
                // Last frame of the sine is not exactly zero, so the
                // pose is stood back on the fit's own values by hand.
                gun.localPosition = bfgRecoilBasePos;
                gun.localRotation = bfgRecoilBaseRot;
                bfgRecoilActive   = false;
            }
            else
            {
                float t    = (bfgRecoilUntil - Time.time) / BfgRecoilLength;
                float kick = Mathf.Sin((1f - Mathf.Clamp01(t)) * Mathf.PI);

                gun.localPosition = bfgRecoilBasePos + Vector3.back * (BfgRecoilKick * kick);
                gun.localRotation = bfgRecoilBaseRot * Quaternion.Euler(-BfgRecoilPitch * kick, 0f, 0f);
            }
        }

        bool trigger;

        try
        {
            trigger = ControllerInputPoller.TriggerFloat(XRNode.RightHand) > 0.5f;
        }
        catch
        {
            return;
        }

        bool fresh = trigger && !bfgTriggerWasDown;
        bfgTriggerWasDown = trigger;

        if (fresh && gunAlive && HamburburData.LocalAdminAccess && Time.time >= bfgNextFire)
            BfgFire();
    }

    // The shot: pose read for the kick, green flash at the slit, the
    // baked blast out to the room, the right hand buzzes - then one
    // slow ball climbs out of the muzzle. Nothing is spent at the
    // trigger: the ball crosses the room and detonates where it lands.
    private static void BfgFire()
    {
        if (!Alive(bfgAssetId))
            return;

        bfgNextFire = Time.time + BfgFireCooldown;

        Transform gun = GTConsole.ConsoleAssets[bfgAssetId].AssetObject.transform;

        // Read the pose now rather than remembering it at fit time: the
        // rate limit guarantees no kick is running, so this is the fit's
        // own values and the ease-back lands exactly on them.
        bfgRecoilBasePos = gun.localPosition;
        bfgRecoilBaseRot = gun.localRotation;
        bfgRecoilActive  = true;
        bfgRecoilUntil   = Time.time + BfgRecoilLength;

        Vector3 muzzle = gun.TransformPoint(0f, BfgMuzzleUp, BfgMuzzleForward);
        Vector3 dir    = gun.TransformDirection(Vector3.forward);

        SsgFlashAt(muzzle, 11f, 17f, 0.12f, new Color(0.35f, 1f, 0.4f));

        // A tight puff of plasma at the slit as the ball climbs out -
        // the flash lights the room, this one gives the muzzle itself
        // something to exhale. No drag here: the puff should punch
        // forward with the ball, not hang at the muzzle.
        BfgParticleCloud(muzzle + dir * 0.1f, 26, new Color(0.55f, 1f, 0.5f, 0.9f),
                new ParticleSystem.MinMaxCurve(2.5f, 6.5f),
                new ParticleSystem.MinMaxCurve(0.04f, 0.12f), 0.4f, 0.4f, false);

        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, bfgAssetId, "Sound", null);

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger != null)
            tagger.StartVibration(false, 1f, 0.16f);

        BfgSpawnBall(muzzle, dir);
    }

    // One energy ball, built in layers so it reads as a boiling
    // plasma globe rather a single sphere: a white-hot core inside a
    // bright shell inside a soft halo, two motes orbiting the whole
    // thing, a green point light riding with it so the room it flies
    // through is lit by it, and a comet trail behind. Everything hangs
    // off the root, so one Destroy clears the lot.
    private static void BfgSpawnBall(Vector3 muzzle, Vector3 dir)
    {
        GameObject ball = new("RIFTIX_BfgBall");

        // Halo: the soft outer glow that makes the ball look bigger
        // than its hit size and blurs its edge against dark walls.
        GameObject halo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(halo.GetComponent<Collider>());
        halo.transform.SetParent(ball.transform, false);
        halo.transform.localScale = Vector3.one * BfgBallHaloSize;

        Renderer haloRenderer = halo.GetComponent<Renderer>();

        if (haloRenderer != null)
        {
            Material material = FinaleTransparentMaterial(new Color(0.35f, 1f, 0.4f, 0.22f));

            if (material != null)
                SetFxMaterial(haloRenderer, material);
            else
                Object.Destroy(halo);
        }

        // Shell: the bright green body of the ball, slightly
        // transparent so the core burns through it.
        GameObject shell = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(shell.GetComponent<Collider>());
        shell.transform.SetParent(ball.transform, false);
        shell.transform.localScale = Vector3.one * BfgBallShellSize;

        Renderer shellRenderer = shell.GetComponent<Renderer>();

        if (shellRenderer != null)
        {
            Material material = FinaleTransparentMaterial(new Color(0.45f, 1f, 0.45f, 0.55f));

            if (material != null)
                SetFxMaterial(shellRenderer, material);
            else
                Object.Destroy(shell);
        }

        // Core: the white-hot centre, opaque so it never washes out.
        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(core.GetComponent<Collider>());
        core.transform.SetParent(ball.transform, false);
        core.transform.localScale = Vector3.one * BfgBallCoreSize;

        Renderer coreRenderer = core.GetComponent<Renderer>();

        if (coreRenderer != null)
        {
            SetFxMaterial(coreRenderer, FinaleOpaqueMaterial(new Color(0.85f, 1f, 0.6f)));
        }

        // Two motes orbiting on different axes: the ball visibly
        // churns instead of sliding down the room.
        Transform moteA = BfgMakeMote(ball.transform, 0.30f, 0.055f);
        Transform moteB = BfgMakeMote(ball.transform, 0.34f, 0.045f);

        // The light it carries: this is what sells the blast in a dark
        // arena - the ball paints green on every wall it passes.
        GameObject glowObject = new("RIFTIX_BfgGlow");
        glowObject.transform.SetParent(ball.transform, false);

        Light glow = glowObject.AddComponent<Light>();
        glow.type      = LightType.Point;
        glow.color     = new Color(0.4f, 1f, 0.45f);
        glow.range     = 7f;
        glow.intensity = 3.4f;
        glow.shadows   = LightShadows.None;

        // Two trails: a wide soft one for the smear and a thin bright
        // filament down its middle, so the comet has a spine.
        TrailRenderer trail = ball.AddComponent<TrailRenderer>();
        trail.time                 = 0.55f;
        trail.minVertexDistance    = 0.02f;
        trail.widthCurve           = AnimationCurve.EaseInOut(0f, 0.42f, 1f, 0.02f);
        trail.shadowCastingMode    = UnityEngine.Rendering.ShadowCastingMode.Off;
        trail.receiveShadows       = false;

        Material trailMaterial = FinaleTransparentMaterial(new Color(0.4f, 1f, 0.45f, 0.8f));

        if (trailMaterial != null)
            SetFxMaterial(trail, trailMaterial);

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(new Color(0.55f, 1f, 0.5f), 0f),
                        new GradientColorKey(new Color(0.3f, 1f, 0.4f), 1f),
                },
                new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) });
        trail.colorGradient = gradient;

        // The spine trail rides a child at the ball's centre: two
        // TrailRenderers stacked on one object is not something to
        // rely on, and a child at the origin records the same path
        // anyway.
        GameObject spineObject = new("RIFTIX_BfgSpine");
        spineObject.transform.SetParent(ball.transform, false);

        TrailRenderer spine = spineObject.AddComponent<TrailRenderer>();
        spine.time                 = 0.28f;
        spine.minVertexDistance    = 0.02f;
        spine.widthCurve           = AnimationCurve.EaseInOut(0f, 0.14f, 1f, 0.01f);
        spine.shadowCastingMode    = UnityEngine.Rendering.ShadowCastingMode.Off;
        spine.receiveShadows       = false;

        Material spineMaterial = FinaleOpaqueMaterial(new Color(0.9f, 1f, 0.7f));

        if (spineMaterial != null)
            SetFxMaterial(spine, spineMaterial);

        Gradient spineGradient = new();
        spineGradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        spine.colorGradient = spineGradient;

        ball.transform.position = muzzle + dir * 0.15f;

        bfgBalls.Add(new BfgBall
        {
                Visual    = ball,
                Dir       = dir,
                Remaining = BfgReach,
                Born      = Time.time,
                Core      = core != null ? core.transform : null,
                Shell     = shell != null ? shell.transform : null,
                MoteA     = moteA,
                MoteB     = moteB,
                Glow      = glow,
        });
    }

    // One orbiting mote: a small bright bead parented to the ball at
    // the given radius, spun around a tilted plane by BfgFlyBalls.
    private static Transform BfgMakeMote(Transform parent, float radius, float size)
    {
        GameObject mote = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(mote.GetComponent<Collider>());
        mote.transform.SetParent(parent, false);
        mote.transform.localScale = Vector3.one * size;

        Renderer renderer = mote.GetComponent<Renderer>();

        if (renderer != null)
        {
            SetFxMaterial(renderer, FinaleOpaqueMaterial(new Color(0.95f, 1f, 0.7f)));
        }

        // Radius baked into the local position: the fly loop only
        // rotates it, so the orbit never drifts.
        mote.transform.localPosition = new Vector3(radius, 0f, 0f);

        return mote.transform;
    }

    // Advance every ball: the room's own geometry eats it first (a ray
    // down the sailing line each frame), then the demons - stripped of
    // colliders at spawn, so their hit box is the renderers' bounds
    // and that ray only ever sees the room. Whatever it meets,
    // detonates there; otherwise the ball runs out of road at the end
    // of its reach or its clock and detonates on empty ground.
    private static void BfgFlyBalls()
    {
        for (int i = bfgBalls.Count - 1; i >= 0; i--)
        {
            BfgBall ball = bfgBalls[i];

            if (ball.Visual == null)
            {
                bfgBalls.RemoveAt(i);
                continue;
            }

            float   step = BfgBallSpeed * Time.deltaTime;
            Vector3 from = ball.Visual.transform.position;

            if (Physics.Raycast(from, ball.Dir, out RaycastHit bar, step,
                                ConsoleUtils.NoInvisLayerMask()))
            {
                Vector3 wall = bar.point;

                Object.Destroy(ball.Visual);
                bfgBalls.RemoveAt(i);

                BfgDetonate(wall, -1, ball.Dir);
                continue;
            }

            int   hitId     = -1;
            float hitDist   = float.MaxValue;
            int[] targets   = { wendigoAssetId, domainGuardId, doomSlayerAssetId, skinwalkerAssetId };

            foreach (int id in targets)
            {
                if (!Alive(id))
                    continue;

                Renderer[] renderers =
                        GTConsole.ConsoleAssets[id].AssetObject
                                .GetComponentsInChildren<Renderer>(true);

                if (renderers.Length == 0)
                    continue;

                Bounds b = renderers[0].bounds;

                for (int r = 1; r < renderers.Length; r++)
                    b.Encapsulate(renderers[r].bounds);

                if (b.IntersectRay(new Ray(from, ball.Dir), out float dist) &&
                    dist <= step && dist < hitDist)
                {
                    hitId   = id;
                    hitDist = dist;
                }
            }

            if (hitId >= 0)
            {
                Vector3 land = from + ball.Dir * hitDist;

                Object.Destroy(ball.Visual);
                bfgBalls.RemoveAt(i);

                BfgDetonate(land, hitId, ball.Dir);
                continue;
            }

            ball.Remaining -= step;
            ball.Visual.transform.position += ball.Dir * step;

            // The ball boils as it flies: the shells breathe against
            // each other, the motes orbit on their tilted planes and
            // the glow flickers like an arc. All null-guarded - a
            // layer whose material failed to build is simply skipped.
            float age = Time.time - ball.Born;

            if (ball.Core != null)
            {
                float pulse = 1f + 0.18f * Mathf.Sin(age * 22f);
                ball.Core.localScale = Vector3.one * (BfgBallCoreSize * pulse);
            }

            if (ball.Shell != null)
            {
                float breathe = 1f + 0.10f * Mathf.Sin(age * 22f + 1.6f);
                ball.Shell.localScale = Vector3.one * (BfgBallShellSize * breathe);
                ball.Shell.Rotate(0f, 60f * Time.deltaTime, 0f);
            }

            // The motes orbit by swinging their own local offset round
            // the ball - rotating the mote itself would only spin it
            // in place, since a child's position comes from the
            // parent, not from its own rotation.
            if (ball.MoteA != null)
            {
                ball.MoteA.localPosition =
                        Quaternion.Euler(0f, 420f * Time.deltaTime, 0f) * ball.MoteA.localPosition;
            }

            if (ball.MoteB != null)
            {
                ball.MoteB.localPosition =
                        Quaternion.Euler(260f * Time.deltaTime, 130f * Time.deltaTime, 0f) *
                        ball.MoteB.localPosition;
            }

            if (ball.Glow != null)
                ball.Glow.intensity = 3.4f + 0.9f * Mathf.Sin(age * 26f);

            if (ball.Remaining > 0f && Time.time - ball.Born < BfgBallLife)
                continue;

            Vector3 air = ball.Visual.transform.position;

            Object.Destroy(ball.Visual);
            bfgBalls.RemoveAt(i);

            BfgDetonate(air, -1, ball.Dir);
        }
    }

    // The detonation: a wider light spike, a plasma burst of fast
    // shards plus a hanging glow cloud, then the three-ring shock -
    // inner snap, main swell, lingering echo - and a bigger spark
    // hail. Then the BFG's own trick, a zap beam out to every demon
    // inside the blast. Each beam spends its point where it lands:
    // one for the caught, all three for the one the ball hit dead on,
    // and every victim is shoved back along its own beam.
    private static void BfgDetonate(Vector3 pos, int directId, Vector3 shotDir)
    {
        // A wider, brighter spike than the muzzle's: this is the
        // moment the whole room should turn green.
        SsgFlashAt(pos, 16f, 22f, 0.18f, new Color(0.35f, 1f, 0.4f));

        BfgBlastBurst(pos);

        CoroutineManager.Instance.StartCoroutine(BfgShockwave(pos));
        BfgSparks(pos);

        int[] targets = { wendigoAssetId, domainGuardId, doomSlayerAssetId, skinwalkerAssetId };

        foreach (int id in targets)
        {
            if (!Alive(id))
                continue;

            // Same corpse guard as the shotgun: no re-stamp, no
            // knockback, no phantom HP toast while the death plays.
            if (demonDying.Contains(id))
                continue;

            // A demon stamped when it spawned is the normal case; one
            // that slipped in without still gets its full three points.
            if (!demonHp.ContainsKey(id))
                StampDemon(id, demonBaseScale.TryGetValue(id, out float s) ? s : 1f);

            Renderer[] renderers =
                    GTConsole.ConsoleAssets[id].AssetObject
                            .GetComponentsInChildren<Renderer>(true);

            if (renderers.Length == 0)
                continue;

            Bounds b = renderers[0].bounds;

            for (int r = 1; r < renderers.Length; r++)
                b.Encapsulate(renderers[r].bounds);

            Vector3 toDemon = b.center - pos;

            if (toDemon.magnitude > BfgBlastRadius)
                continue;

            bool direct = id == directId;
            int  damage = direct ? BfgDirectDamage : BfgSplashDamage;

            // The direct victim is shoved down the shot line, the
            // caught are pushed out from the blast.
            Vector3 shove = direct ? shotDir : toDemon;

            CoroutineManager.Instance.StartCoroutine(
                    BfgZapBeam(pos, b.center, id, damage, shove));
        }
    }

    // The plasma burst at the blast's heart: a fast shell of green
    // shards blowing outward and a slower cloud of glow hanging where
    // the ball was, so the detonation has both a punch and an
    // after-image. Materials go through SetFxMaterial, so the cleaner
    // frees them with the burst object.
    // Blast at the muzzle. `scale` exists for the BFG 10000: the same
    // burst authored for a thirty metre gun reads as nothing on a
    // seventy metre one, so speed, size and gravity all
    // ride the gun's own scale and the cloud grows with the cannon.
    private static void BfgBlastBurst(Vector3 pos, float scale = 1f)
    {
        BfgParticleCloud(pos, 90, new Color(0.55f, 1f, 0.5f, 0.95f),
                new ParticleSystem.MinMaxCurve(7f * scale, 16f * scale),
                new ParticleSystem.MinMaxCurve(0.05f * scale, 0.16f * scale),
                0.55f, 1.6f * scale, false);

        BfgParticleCloud(pos, 46, new Color(0.4f, 1f, 0.45f, 0.5f),
                new ParticleSystem.MinMaxCurve(0.6f * scale, 2.4f * scale),
                new ParticleSystem.MinMaxCurve(0.30f * scale, 0.85f * scale),
                1.5f, -0.15f * scale, true);
    }

    // One cloud: a world-space burst of billboards with drag and a
    // colour-over-life fade, self-destroying after its lifetime.
    private static void BfgParticleCloud(Vector3 pos, int count, Color colour,
            ParticleSystem.MinMaxCurve speed, ParticleSystem.MinMaxCurve size,
            float lifetime, float gravity, bool drag)
    {
        GameObject cloud = new("RIFTIX_BfgCloud");
        cloud.transform.position = pos;

        ParticleSystem particles = cloud.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = particles.main;
        main.loop            = false;
        main.playOnAwake     = true;
        main.duration        = 0.5f;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(lifetime * 0.45f, lifetime);
        main.startSpeed      = speed;
        main.startSize       = size;
        main.startColor      = colour;
        main.gravityModifier = gravity;
        main.maxParticles    = count;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        ParticleSystem.EmissionModule emission = particles.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts([new ParticleSystem.Burst(0f, (short)count)]);

        ParticleSystem.ShapeModule shape = particles.shape;
        shape.shapeType       = ParticleSystemShapeType.Sphere;
        shape.radius          = 0.35f;
        shape.radiusThickness = 1f;

        if (drag)
        {
            // Drag through the limit module (this Unity reference has
            // no VelocityOverLifetime.drag): cap the speed and let the
            // dampen factor bleed it off, so the cloud hangs instead
            // of spraying straight through the wall.
            ParticleSystem.LimitVelocityOverLifetimeModule slow = particles.limitVelocityOverLifetime;
            slow.enabled = true;
            slow.space   = ParticleSystemSimulationSpace.World;
            slow.limit   = new ParticleSystem.MinMaxCurve(1f);
            slow.dampen  = 0.5f;
        }

        ParticleSystem.ColorOverLifetimeModule colorOverLife = particles.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(colour, 0.35f),
                        new GradientColorKey(new Color(colour.r, colour.g, colour.b, 0f), 1f),
                },
                new[]
                {
                        new GradientAlphaKey(colour.a, 0f),
                        new GradientAlphaKey(colour.a * 0.7f, 0.45f),
                        new GradientAlphaKey(0f, 1f),
                });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer renderer = cloud.GetComponent<ParticleSystemRenderer>();

        Shader shader =
                Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");

        if (shader != null)
        {
            Material material = new(shader);
            material.mainTexture = GetSteamParticleTexture();
            SetFxMaterial(renderer, material);
        }

        renderer.renderMode = ParticleSystemRenderMode.Billboard;

        // Dead entries from earlier bursts are swept out here, so the
        // list stays proportional to what is actually in the air.
        for (int i = bfgClouds.Count - 1; i >= 0; i--)
        {
            if (bfgClouds[i] == null)
                bfgClouds.RemoveAt(i);
        }

        bfgClouds.Add(cloud);

        Object.Destroy(cloud, lifetime + 1f);
    }

    // One zap beam: a green sliver stretched from the blast to the
    // demon, standing for a fifth of a second so the room sees the
    // beam land before the point is spent on arrival.
    private static IEnumerator BfgZapBeam(Vector3 from, Vector3 to, int id, int damage,
            Vector3 shove)
    {
        // Which gun this shot belongs to: if it is switched off (or the
        // room changes) during the beam's flight, DropBfgFX has already
        // taken the visual down and the damage must not land from an
        // invisible shot.
        int     gun    = bfgAssetId;
        Vector3 span   = to - from;
        float   length = span.magnitude;
        GameObject beam = null;

        if (length > 0.05f)
        {
            // Two nested slivers: a wide soft sheath that lights the
            // air and a thin white-hot core down its middle, both
            // rebuilt each frame of the flicker so the beam crackles
            // instead of sitting there like a stick.
            beam = new GameObject("RIFTIX_BfgZap");

            GameObject glow = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(glow.GetComponent<Collider>());
            glow.transform.SetParent(beam.transform, false);

            Renderer glowRenderer = glow.GetComponent<Renderer>();

            if (glowRenderer != null)
            {
                Material material = FinaleTransparentMaterial(new Color(0.4f, 1f, 0.45f, 0.5f));

                if (material != null)
                    SetFxMaterial(glowRenderer, material);
                else
                    Object.Destroy(glow);
            }

            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(core.GetComponent<Collider>());
            core.transform.SetParent(beam.transform, false);

            Renderer coreRenderer = core.GetComponent<Renderer>();

            if (coreRenderer != null)
            {
                SetFxMaterial(coreRenderer, FinaleOpaqueMaterial(new Color(0.92f, 1f, 0.75f)));
            }

            beam.transform.position   = from + span * 0.5f;
            beam.transform.rotation   = Quaternion.LookRotation(span / length);

            bfgBeams.Add(beam);

            float life = BfgBeamLife;
            float born = Time.time;

            while (Time.time - born < life)
            {
                if (beam == null)
                    break;

                // Flicker: the widths jitter and the whole beam
                // shrinks slightly as it burns down, so it reads as
                // current in the air rather than a rigid bar.
                float k        = (Time.time - born) / life;
                float crackle  = 0.75f + 0.45f * Mathf.PerlinNoise(Time.time * 40f, id * 7.3f);
                float width    = Mathf.Lerp(1f, 0.35f, k) * crackle;

                if (glow != null)
                {
                    glow.transform.localScale =
                            new Vector3(BfgBeamGlowWidth * width, BfgBeamGlowWidth * width, length);
                }

                if (core != null)
                {
                    core.transform.localScale =
                            new Vector3(BfgBeamCoreWidth * width, BfgBeamCoreWidth * width, length);
                }

                yield return null;
            }

            bfgBeams.Remove(beam);

            if (beam != null)
                Object.Destroy(beam);
        }

        // The gun may have gone (switch off, room change) while the
        // beam was in the air - no invisible hit.
        if (bfgAssetId != gun)
            yield break;

        BfgHurtDemon(id, damage, shove);
    }

    // The shock: three rings for the price of one slot. An inner
    // sphere snaps out fast and bright, the main shell swells after it
    // the way it always did, and a wide low-alpha ring lingers last -
    // the blast has a punch, a body and an echo instead of one
    // expanding ball. All three are children of one root kept in the
    // single bfgShock slot, so a second detonation still takes the
    // older shock down whole.
    private static IEnumerator BfgShockwave(Vector3 pos)
    {
        GameObject root = new GameObject("RIFTIX_BfgShock");
        root.transform.position = pos;

        GameObject inner = BfgShockLayer(root.transform, 0.28f,
                new Color(0.85f, 1f, 0.7f, 0.85f), out Material innerMat);

        GameObject main = BfgShockLayer(root.transform, 0.4f,
                new Color(0.45f, 1f, 0.5f, 0.75f), out Material mainMat);

        GameObject echo = BfgShockLayer(root.transform, 0.5f,
                new Color(0.4f, 1f, 0.5f, 0.4f), out Material echoMat);

        if (inner == null && main == null && echo == null)
        {
            Object.Destroy(root);
            yield break;
        }

        // One slot: a second detonation closer than the rings' own
        // life would strand the older shock animating past a Remove or
        // a room change - take the old one down first.
        if (bfgShock != null)
            UnityEngine.Object.Destroy(bfgShock);

        bfgShock = root;

        float duration = BfgShockDuration;
        float elapsed  = 0f;

        // Each layer: start scale, end scale, when it starts fading
        // and how long its own fade takes. The inner is over quickly,
        // the main carries the shape, the echo outlives them both.
        while (elapsed < duration)
        {
            yield return null;

            if (root == null)
                break;

            elapsed += Time.deltaTime;

            BfgGrowShockLayer(inner, innerMat, 0.85f, elapsed, 0.40f, BfgBlastRadius * 0.55f, 0.10f, 0.22f);
            BfgGrowShockLayer(main,  mainMat,  0.75f, elapsed, 0.40f, BfgBlastRadius * 0.85f, 0.14f, 0.31f);
            BfgGrowShockLayer(echo,  echoMat,  0.40f, elapsed, 0.50f, BfgBlastRadius * 1.15f, 0.18f, 0.42f);
        }

        if (root != null)
            Object.Destroy(root);

        if (bfgShock == root)
            bfgShock = null;
    }

    // One ring of the shock: a collider-less sphere parented to the
    // root and painted with a transparent material (all three rings
    // fade by alpha, so an opaque shader would leave the inner one
    // popping out at full blast), handed back with its material so
    // the growth loop fades the exact instance SetFxMaterial tracked
    // - reading renderer.material back would clone a second copy the
    // cleaner never sees. Null material means the shader hunt came up
    // empty; the caller skips that layer rather than failing the
    // blast.
    private static GameObject BfgShockLayer(Transform parent, float scale, Color colour,
            out Material material)
    {
        material = null;

        GameObject layer = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(layer.GetComponent<Collider>());
        layer.transform.SetParent(parent, false);
        layer.transform.localScale = Vector3.one * scale;

        Renderer renderer = layer.GetComponent<Renderer>();

        if (renderer == null)
        {
            Object.Destroy(layer);
            return null;
        }

        material = FinaleTransparentMaterial(colour);

        if (material == null)
        {
            Object.Destroy(layer);
            return null;
        }

        SetFxMaterial(renderer, material);
        return layer;
    }

    // Advance one ring: swell from start to end over the given window,
    // then thin its alpha away over its own fade. The fade is computed
    // from the layer's ORIGINAL alpha each frame - multiplying the
    // current one would compound and black the ring out early. A layer
    // that failed to build reads null and is left alone.
    private static void BfgGrowShockLayer(GameObject layer, Material material, float baseAlpha,
            float elapsed, float from, float to, float growTime, float fadeAt)
    {
        if (layer == null)
            return;

        float grow = Mathf.Clamp01(elapsed / growTime);
        float size = Mathf.Lerp(from, to, grow);

        layer.transform.localScale = Vector3.one * size;

        if (material == null)
            return;

        Color colour = material.color;
        float fade  = Mathf.Clamp01((elapsed - fadeAt) / (BfgShockDuration - fadeAt));

        material.color = new Color(colour.r, colour.g, colour.b, baseAlpha * (1f - fade));
    }

    // The spark burst: slivers and beads thrown out of the blast in
    // two shades of green plus a few white-hot ones, flying with drag
    // and shrinking to nothing. The white ones are the rare embers
    // that read as heat rather than light. The two colours are
    // optional: every existing caller takes the BFG green, and the
    // 10000's wall hit passes white - same flight, same shrink,
    // different tint.
    private static void BfgSparks(Vector3 pos, Color? hotColour = null,
            Color? coolColour = null)
    {
        for (int i = 0; i < BfgSparkCount; i++)
        {
            bool hot = i % 5 == 0;

            GameObject spark = GameObject.CreatePrimitive(
                    i % 3 == 0 ? PrimitiveType.Sphere : PrimitiveType.Cube);
            Object.Destroy(spark.GetComponent<Collider>());
            spark.name = "RIFTIX_BfgSpark";

            Vector3 dir = UnityEngine.Random.onUnitSphere;

            spark.transform.position = pos + dir * 0.2f;
            spark.transform.rotation = Quaternion.LookRotation(dir);

            float thick = hot ? 0.05f : 0.025f;
            float reach = hot ? 0.14f : UnityEngine.Random.Range(0.22f, 0.4f);

            Vector3 baseScale = i % 3 == 0
                    ? Vector3.one * UnityEngine.Random.Range(0.03f, 0.06f)
                    : new Vector3(thick, thick, reach);

            spark.transform.localScale = baseScale;

            Renderer renderer = spark.GetComponent<Renderer>();

            if (renderer != null)
            {
                Color colour = hot
                        ? (hotColour ?? new Color(0.95f, 1f, 0.8f))
                        : (coolColour ?? new Color(0.5f, 1f, 0.45f));

                SetFxMaterial(renderer, FinaleOpaqueMaterial(colour));
            }

            bfgSparks.Add(new BfgSpark
            {
                    Visual    = spark,
                    Vel       = dir * UnityEngine.Random.Range(6f, hot ? 14f : 11f),
                    Until     = Time.time + UnityEngine.Random.Range(0.35f, hot ? 0.7f : 0.55f),
                    Born      = Time.time,
                    BaseScale = baseScale,
            });
        }
    }

    // Advance the sparks: straight flight with drag, shrinking over
    // their last stretch, dead on the deadline.
    private static void BfgFlySparks()
    {
        for (int i = bfgSparks.Count - 1; i >= 0; i--)
        {
            BfgSpark spark = bfgSparks[i];

            if (spark.Visual == null || Time.time >= spark.Until)
            {
                if (spark.Visual != null)
                    Object.Destroy(spark.Visual);

                bfgSparks.RemoveAt(i);
                continue;
            }

            spark.Visual.transform.position += spark.Vel * Time.deltaTime;
            spark.Vel *= 1f - 2.2f * Time.deltaTime;

            // Tumble as it flies, and shrink from the size it was
            // born at - a bead stays a bead, a sliver stays a sliver.
            spark.Visual.transform.Rotate(spark.Vel.normalized, 360f * Time.deltaTime,
                    Space.World);

            float left   = spark.Until - spark.Born;
            float remain = spark.Until - Time.time;
            float shrink = Mathf.Clamp01(remain / Mathf.Max(left, 0.01f));

            spark.Visual.transform.localScale = spark.BaseScale * (0.15f + 0.85f * shrink);
        }
    }

    // The zap landed: the point is spent here rather than at the
    // trigger - green spark on the demon, the shove backwards, the
    // callout, and the last point starts the death sequence. The
    // shotgun's own spark, knockback and death sequence serve every
    // gun in this menu; only the arithmetic (damage per zap) differs.
    private static void BfgHurtDemon(int id, int damage, Vector3 dir)
    {
        if (!Alive(id) || !demonHp.ContainsKey(id))
            return;

        int hp = demonHp[id] - damage;

        if (hp > 0)
        {
            demonHp[id] = hp;

            NotifiLib.SendNotification(
                    DemonName(id) +
                    $" hit - <color=red>{hp}</color> HP left.");

            CoroutineManager.Instance.StartCoroutine(SsgKnockBack(id, dir));
            return;
        }

        demonHp[id] = 0;

        CoroutineManager.Instance.StartCoroutine(SsgKillDemon(id));
    }

    private static void DropBfgFX()
    {
        // Everything in the air dies with the gun that fired it:
        // nothing is left flying after the button reads OFF.
        foreach (BfgBall ball in bfgBalls)
        {
            if (ball.Visual != null)
                Object.Destroy(ball.Visual);
        }

        bfgBalls.Clear();

        foreach (BfgSpark spark in bfgSparks)
        {
            if (spark.Visual != null)
                Object.Destroy(spark.Visual);
        }

        bfgSparks.Clear();

        foreach (GameObject beam in bfgBeams)
        {
            if (beam != null)
                Object.Destroy(beam);
        }

        bfgBeams.Clear();

        // The blast clouds mostly expire on their own, but one caught
        // mid-burst by a switch-off goes down here with the rest.
        foreach (GameObject cloud in bfgClouds)
        {
            if (cloud != null)
                Object.Destroy(cloud);
        }

        bfgClouds.Clear();

        if (bfgShock != null)
            Object.Destroy(bfgShock);

        bfgShock         = null;
        bfgRecoilActive  = false;
        bfgTriggerWasDown = false;
    }

    // ---------------------------------------------------------------------
    // The BFG 10000 from DOOM Eternal, built by BuildBfg10kBundle in the
    // 6000.2.9f1 bundle project and committed under bundles/riftix_bfg10k.
    // It does NOT ride a hand or your body: it is placed WORLD-side and
    // STANDS ON THE GROUND in front of you like the game's cannon -
    // thirty metres of barrel on its own base, dwarfing everything in
    // the room - and stays there when you walk away. The RIGHT STICK
    // turns it: holding sideways yaws the turret about its rotor line
    // so you can aim the barrel anywhere, base planted. Press A (the
    // right face button - while the gun is up, A is taken off the menu
    // and B still opens it) and it charges for ten seconds - a green
    // orb at the muzzle swells and lights the gun green the whole time
    // - then fires ITSELF, no second press: flash, baked blast, plasma
    // burst at the muzzle, ONE LONG green beam down the barrel that
    // runs into whatever stands in front of it (the Critter map wall,
    // a rock, a player in the way - it stops THERE and bursts on the
    // impact), plus one thick green beam per RIFTIX player in the
    // room - the players publishing the riftix property, i.e. the
    // ones on your menu, never a normal player - each beam STICKING
    // to its target for as long as it burns. On PC, keyboard M runs
    // the same ten-second charge A does. The beams do NOTHING
    // to the target: no damage, no shove, no kill - they light them
    // up and that is the whole trick (same policy as every kill
    // effect on this page: local FX only). Admin-gated like the rest
    // of the page: CanSpawn at spawn time plus LocalAdminAccess inside
    // the tick.
    // ---------------------------------------------------------------------

    private const string Bfg10kBundle = "riftix_bfg10k";
    private const string Bfg10kAsset  = "Bfg10kRiftix";

    // BindObject's anchor slots are NOT used: no anchor command means
    // the wrapper stays in world space, which is the whole point - it
    // stands on the ground instead of following anybody.

    // What the BUNDLE was authored at. Every local coordinate inside
    // the prefab - the Muzzle child, the Pivot child, the body - is
    // in these units, and Bfg10kScale turns them into the seventy
    // metres you actually see. Keeping the two apart is what lets a
    // thirty metre mesh stand as a seventy metre cannon without
    // rebuilding the bundle: the mesh is scaled once through
    // asset-setscale, and anything LOCAL (fallback muzzle, aim pivot)
    // is multiplied by hand while anything WORLD (placement, beam
    // widths) is simply written in metres.
    private const float Bfg10kMeshLen  = 30f;
    private const float Bfg10kMeshHalf = Bfg10kMeshLen * 0.5f;

    // The stand, in metres - the gun you SEE. Seventy: big enough to
    // dwarf the room, small enough that the whole turret reads in
    // one glance from where you stand. The model's height runs
    // 0.2647 of its length (the Y bounds over the long axis), so
    // half-height is what lifts the base onto the ground the ray
    // finds instead of burying the gun to its middle. Ahead is
    // measured to the gun's CENTRE: half a barrel plus a metre of
    // clearance keeps your own collider out of its rear plate.
    private const float Bfg10kLength   = 70f;
    private const float Bfg10kScale    = Bfg10kLength / Bfg10kMeshLen;
    private const float Bfg10kHalfLen  = Bfg10kLength * 0.5f;
    private const float Bfg10kHalfHigh = Bfg10kLength * 0.2647f;
    private const float Bfg10kAhead    = Bfg10kHalfLen + 1.2f;

    // One full charge and what comes out of it: ten seconds to the
    // self-fire, each lock-on beam burning 1.6 s behind the player it
    // follows, and the star line's widths - wider than the BFG 9000's
    // zap because this one is the show, and scaled for a cannon whose
    // muzzle sits sixteen metres out. The MAIN beam (the long green
    // line that runs into the wall) gets its own fatter widths below:
    // it is the shot you actually watch.
    private const float Bfg10kChargeTime = 10f;
    private const float Bfg10kBeamLife    = 1.8f;
    private const float Bfg10kBeamGlow    = 1.90f * Bfg10kScale;
    private const float Bfg10kBeamCore    = 0.62f * Bfg10kScale;

    // The main shot: one LONG green beam straight down the barrel
    // that stops at whatever stands in front of it - the Critter map
    // wall, a rock, a player in the way - and bursts where it lands.
    // Six hundred metres of reach so the beam crosses the whole map
    // when the way is clear (it still stops dead on real geometry);
    // three seconds of burn so it reads as a beat, not a flicker.
    // Widths scale with the gun: five times the cannon, five times
    // the line, so it keeps the same proportion it had at thirty.
    private const float Bfg10kShotLife  = 3f;
    private const float Bfg10kShotRange = 600f;
    private const float Bfg10kShotGlow  = 3.40f * Bfg10kScale;
    private const float Bfg10kShotCore  = 0.92f * Bfg10kScale;

    // Nothing within this of the mouth may end the beam: the barrel
    // itself, its own FX, any collider riding alongside the muzzle.
    // Real walls sit metres clear of the tip, so a hit inside this
    // radius is the gun meeting itself, not the shot meeting the
    // world. Scaled with the gun - seven metres at seventy - so the
    // rule keeps the same meaning it had at thirty.
    private const float Bfg10kMuzzleClear = 3f * Bfg10kScale;

    // The charge orb: born at the muzzle, swells from a bead past
    // five metres over the ten seconds - in PREFAB units, so the
    // muzzle's scale turns that into one and a half metres at the
    // start and eleven at the peak on the seventy metre gun.
    // Readable from where you watch it, thirty-six metres back.
    private const float Bfg10kOrbMin = 0.60f;
    private const float Bfg10kOrbMax = 4.80f;

    // Fallback muzzle when the built prefab's Muzzle child is missing.
    // This is a LOCAL coordinate - TransformPoint and localPosition
    // both multiply by the root's scale on the way out - so it stays
    // in prefab units (half the authored thirty metres) and the
    // scale turns it into the seventy-five metres it should be.
    private const float Bfg10kMuzzleFallback = Bfg10kMeshHalf;

    private static int   bfg10kAssetId = -1;
    private static bool  bfg10kAWasDown;
    private static bool  bfg10kCharging;
    private static float bfg10kChargeStart;

    // Joystick aim: the RIGHT stick sweeps the standing gun - X yaws
    // it left/right, Y pitches the barrel up/down - about the turret
    // line (the prefab's Pivot child, on the rotor group's centre).
    // The root pivot is the model's bounds centre, a couple of metres
    // off that line, so the root slides AGAINST every move: the
    // rotor point stays planted through yaw AND pitch while the
    // barrel sweeps around it. The BASE does not follow any of it -
    // the pedestal groups are captured at their planted world pose
    // on the first throw and re-imposed every frame after the root
    // moves (Bfg10kCaptureBase / Bfg10kPinBase), so the foot of the
    // cannon never turns or tilts; only the gun above it does. Pose
    // sends are throttled to one every 0.15 s; the remembered pose
    // takes every change, pitch included, so the twelve second
    // resend and Console's late-join sync both see the aim as it
    // stands and the room watches the barrel tilt.
    private const float Bfg10kAimSpeed       = 100f; // yaw degrees per second at full throw
    private const float Bfg10kAimPitchSpeed  = 60f;  // pitch degrees per second
    private const float Bfg10kPitchMin       = -45f; // barrel up (negative X tips +Z skyward)
    private const float Bfg10kPitchMax       = 25f;  // barrel down
    private const float Bfg10kAimDead        = 0.15f; // stick centre band
    private const float Bfg10kAimSendGap     = 0.15f; // seconds between pose sends

    private static bool    bfg10kAimSet;
    private static Vector3 bfg10kAimAxis;   // world point on the turret line
    private static Vector3 bfg10kAimPivot;  // root-local (scaled) offset to that line
    private static float   bfg10kYaw;
    private static float   bfg10kPitch;
    private static bool    bfg10kAimDirty;
    private static float   bfg10kAimSentAt;

    // The pedestal, locked in world space while the gun above it
    // aims: the two base groups, the rotor ring they carry, and the
    // loose ground cylinder beside them. Captured at their planted
    // pose when the first throw lands, re-imposed every frame the
    // root is re-aimed - without this the whole model, foot
    // included, turned with the root and the cannon's base spun on
    // the spot like everything above it.
    private static readonly string[] Bfg10kBaseNames =
    {
        "BFG10000_BASE_METAL",
        "BFG10000_BASE_REC",
        "BFG10000_Rotor_REC",
        "Cylinder001",
    };

    private static Transform[]  bfg10kBaseT;
    private static Vector3[]    bfg10kBaseP;
    private static Quaternion[] bfg10kBaseR;

    // Ground height and centre under the plant, remembered so the
    // charge's ground disc lands on the actual floor under the
    // BASE even when the gun is aimed (pitched, slid) by the time
    // the charge starts.
    private static float   bfg10kGroundY;
    private static Vector3 bfg10kPlantPos;

    // The ground pool and the spine feed, born with the charge in
    // StartCharge, ramped by the clock in GrowOrb, killed with the
    // charge in DropBfg10kCharge.
    private static GameObject bfg10kDisc;
    private static Material   bfg10kDiscMat;
    private static GameObject bfg10kFeed;
    private static Material   bfg10kFeedMat;
    private static Vector3    bfg10kFeedMouth;
    private static Vector3    bfg10kFeedTop;
    private static float      bfg10kFeedStart;

    // The red target-lock plate - "SYSTEM LOCK ENGAGED" hanging in
    // front of your eyes for the whole charge, the way the reference
    // footage's HUD brackets the target while the barrel spins up.
    // A plain local TMP billboard (never a Console asset, never sent:
    // it is the SHOOTER's HUD), born in StartCharge, billboarded and
    // pulsed every frame by LockHudTick, killed with the charge in
    // DropBfg10kCharge. The font and the ZTest arrive a frame or two
    // late, exactly like the nametags, so the tick fills them in.
    private static GameObject   bfg10kLockHud;
    private static TextMeshPro bfg10kLockText;
    private static Material     bfg10kLockMat;
    private static bool         bfg10kLockZTest;

    // The gun's own light show, exactly what the reference footage's
    // charge does to its barrel: every material on the spawn that
    // already carries an emission colour (the side panel, the charge
    // strips, the mouth glow - plus, with a synthetic GREEN base
    // because the pack ships those black, the barrel's loader slot
    // and the two side panels around it, which also darken their
    // albedo while charging so daylight can't wash the green into
    // mint) is captured once, then boosted with
    // the clock so the panels BLAZE green - flickering harder as it
    // runs out, never going white - with white-green slivers
    // crackling over the glowing parts. At the fire they pop
    // white-green and decay back to the baked glow inside half a
    // second; a cancelled charge restores immediately. Materials are
    // written through sharedMaterial (no instancing, nothing to
    // leak) and put back exactly as they were, keyword included; a
    // despawned gun reads fake-null and is skipped. GlowR is the
    // host list for the arcs: renderers that glow, or - if the pack
    // turned out to bake its glow into plain albedo - every renderer
    // on the gun, so the crackle still reads.
    private static Material[] bfg10kGlowM;
    private static Color[]    bfg10kGlowE;
    private static Color[]    bfg10kGlowC;    // what the ramp multiplies: true colour, or
                                              // synthetic green for the barrel's black parts
    private static Color[]    bfg10kGlowA;    // original albedo, put back after the charge
    private static bool[]     bfg10kGlowB;    // synthetic barrel entry: green base + darkened
    private static bool[]     bfg10kGlowK;    // _EMISSION was ON at capture
    private static Renderer[] bfg10kGlowR;
    private static float      bfg10kGlowFlash = -10f;

    // The arcs themselves: three thin slivers, children of the gun
    // so one Drop takes the lot, parked inactive between flickers.
    private static GameObject[] bfg10kArcs;
    private static Material[]   bfg10kArcMat;
    private static float[]      bfg10kArcUntil;

    // The pose it was planted with. Computed ONCE at spawn (or the
    // first moment the bundle lands) and remembered, so the twelve
    // second resend re-sends the SAME spot - recomputing there would
    // drag the standing gun across the room to wherever you walked.
    private static bool     bfg10kPlaced;
    private static Vector3  bfg10kPlacedPos;
    private static Quaternion bfg10kPlacedRot;

    // The charge orb itself: a child of the gun, so it dies with the
    // gun; the point light rides the same object. The charge VFX
    // (halo, pulse ring + sparks) are children of the ORB, so the
    // cleanup that kills the orb takes them too.
    private static GameObject bfg10kOrb;
    private static Light      bfg10kOrbLight;

    // Ramp targets for those, animated every frame in GrowOrb.
    private static GameObject      bfg10kOrbPulse;
    private static Material        bfg10kOrbPulseMat;
    private static GameObject      bfg10kOrbHalo;
    private static Material        bfg10kOrbHaloMat;
    private static GameObject[]    bfg10kOrbArcs;
    private static Material[]      bfg10kOrbArcMats;
    private static ParticleSystem  bfg10kOrbSparks;

    // The luminous layers: the boiling heart of the ball, a wide
    // soft bloom spilling past it, and the four-point lens spike
    // crossing the bloom. All animated in GrowOrb.
    private static Material        bfg10kOrbCoreMat;
    private static GameObject      bfg10kOrbBloom;
    private static Material        bfg10kOrbBloomMat;
    private static GameObject      bfg10kOrbStar;
    private static Material        bfg10kOrbStarMat;

    // Lock-on beams standing in the room, kept so DropBfg10kFX can
    // take them down with the gun that fired them - the BFG 9000's
    // list is its own, so a remove of one gun never kills the other's
    // beams.
    private static readonly List<GameObject> bfg10kBeams = new();

    // Born time for every beam-scoped object, so the orphan sweep
    // can tell a live beam from one whose coroutine died.
    private static readonly Dictionary<GameObject, float> bfg10kFxBorn = new();

    public static string Bfg10kDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("BFG 10000");

        return
                $"BFG 10000: {(button != null && button.enabled
                                    ? "<color=green>ON</color>"
                                    : "<color=red>OFF</color>")}";
    }

    // A is the charge button while the gun is standing: Main's Prefix
    // reads this to take A off the menu (B still opens it), so the
    // press that starts a charge does not flash the menu on the way
    // past. Alive only - while the bundle is still downloading there
    // is no gun to charge and A must keep opening the menu.
    public static bool Bfg10kArmed => Alive(bfg10kAssetId);

    public static void SpawnBfg10k()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("BFG 10000");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (bfg10kAssetId >= 0)
            return;

        bfg10kAssetId = GTConsole.GetFreeAssetID();
        bfg10kPlaced   = false;
        bfg10kAimSet   = false;
        bfg10kAimDirty = false;

        // Same run as the BFG 9000: spawn, colliders out (nobody
        // climbs a cannon). Then the POSE - planted on the ground
        // ahead of you, world-side with no anchor command at all, so
        // it stands and STAYS. Nothing plays at spawn: the beam waits
        // on A.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, Bfg10kBundle, Bfg10kAsset, bfg10kAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, bfg10kAssetId);

        if (Bfg10kPlantPose())
        {
            GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, bfg10kAssetId, bfg10kPlacedPos);
            GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, bfg10kAssetId, bfg10kPlacedRot);
        }

        NotifiLib.SendNotification("BFG 10000 standing on the ground ahead - it's solid, so walk up and climb it. The right stick turns it to aim. Press A (or keyboard M on PC): ten seconds charging, then it fires itself - a long green beam slams into the wall in front plus a lock beam on every RIFTIX player.");

        // Seed the A edge from whatever the button is doing right now,
        // so a button held over from the spawn press cannot read as a
        // fresh charge on the first tick.
        try
        {
            bfg10kAWasDown = ControllerInputPoller.instance.rightControllerPrimaryButton;
        }
        catch
        {
            bfg10kAWasDown = false;
        }

        bfg10kCharging    = false;
        bfg10kChargeStart = 0f;

        CoroutineManager.Instance.StartCoroutine(FitBfg10k());
        CoroutineManager.Instance.StartCoroutine(ResendBfg10k());
    }

    public static void RemoveBfg10k()
    {
        DestroyAsset(bfg10kAssetId);

        bfg10kAssetId = -1;
        bfg10kPlaced   = false;
        bfg10kAimSet   = false;
        bfg10kAimDirty = false;
        DropBfg10kFX();
    }

    // Anyone still downloading the bundle when the spawn burst went out
    // drops the follow-ups, so re-send the pose twelve seconds later -
    // the BFG 9000's resend, with the plant standing in for its
    // re-anchor.
    private static IEnumerator ResendBfg10k()
    {
        int id = bfg10kAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || bfg10kAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        CoroutineManager.Instance.StartCoroutine(FitBfg10k());
    }

    // Plant it: the ground under a point Bfg10kAhead metres ahead of
    // your head, the base lifted half the model's height onto that hit
    // (the pivot is the bounds centre, so without the lift half the
    // gun would stand underground), barrel turned away from you. The
    // downward ray is Console's step check's shape - five up,
    // fourteen down - with the floor under your own feet as the
    // fallback for the day it is spawned over a void. The result is
    // remembered: every later send replants the SAME pose rather than
    // chasing you around the room.
    private static bool Bfg10kPlantPose()
    {
        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null)
            return false;

        Transform head = localRig.headMesh.transform;

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        Vector3 probe = head.position + forward * Bfg10kAhead;

        float groundY;

        if (Physics.Raycast(probe + Vector3.up * 5f, Vector3.down, out RaycastHit ground, 14f))
            groundY = ground.point.y;
        else if (Physics.Raycast(head.position + Vector3.up * 5f, Vector3.down, out RaycastHit own, 14f))
            groundY = own.point.y;
        else
            groundY = head.position.y - 1.6f;

        bfg10kPlaced    = true;
        bfg10kPlacedPos = new Vector3(probe.x, groundY + Bfg10kHalfHigh, probe.z);
        bfg10kPlacedRot = Quaternion.LookRotation(forward);

        // The floor the charge's ground disc pools on - captured
        // here because this is the one place the true ground height
        // is known (the aim slide moves placedPos.y once pitch
        // enters the picture). The plant CENTRE rides along for the
        // same reason: the disc belongs under the base, and the base
        // never follows an aim slide.
        bfg10kGroundY  = groundY;
        bfg10kPlantPos = bfg10kPlacedPos;

        // Fresh plant: the aim capture (turret line in world space)
        // belongs to the OLD pose - recapture on the next throw.
        bfg10kAimSet  = false;
        bfg10kAimDirty = false;

        return true;
    }

    // The cannon is climbable: box colliders fitted to every mesh
    // on the spawn. The pack ships NONE - the console's own
    // asset-destroycolliders sweeps an empty set - so before this
    // the seventy metre gun was a hologram you walked straight
    // through. The one second of delay puts the fit AFTER the
    // spawn-time and twelve-second destroycolliders sweeps (the
    // resend re-runs Fit, so this one hook covers both), and the
    // check inside makes it idempotent: a collider already fitted
    // is never doubled. Our own FX are named RIFTIX_ and are never
    // fitted - the charge orb and the arcs must stay harmless to
    // the shot and to your hands - and the shot itself skips gun
    // children, so the beam leaves the muzzle exactly as before.
    private static IEnumerator Bfg10kFitColliders()
    {
        int id = bfg10kAssetId;

        yield return new WaitForSeconds(1f);

        if (!Alive(id) || bfg10kAssetId != id)
            yield break;

        foreach (MeshFilter filter in GTConsole.ConsoleAssets[id].AssetObject
                .GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter == null || filter.sharedMesh == null)
                continue;

            if (filter.gameObject.name.StartsWith("RIFTIX_"))
                continue;

            if (filter.GetComponent<Collider>() != null)
                continue;

            Bounds bounds = filter.sharedMesh.bounds;

            if (bounds.size.sqrMagnitude < 0.0001f)
                continue;

            BoxCollider box = filter.gameObject.AddComponent<BoxCollider>();

            // Mesh space, not world: the box scales and turns with
            // the gun's own transform, so the aim's right stick
            // carries it and the seventy metre scale lands it on
            // the visible surface without any tuning here.
            box.center = bounds.center;
            box.size   = bounds.size;
        }
    }

    // Wait out the bundle, then hand the gun its pose: the remembered
    // plant if there is one (the resend path - same spot as before),
    // a fresh plant if the spawn-time one never ran (no rig yet).
    private static IEnumerator FitBfg10k()
    {
        int assetId = bfg10kAssetId;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId) || bfg10kAssetId != assetId)
            yield break;

        yield return null;
        yield return null;

        if (!bfg10kPlaced && !Bfg10kPlantPose())
            yield break;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, assetId, bfg10kPlacedPos);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, assetId, bfg10kPlacedRot);

        // The scale that turns the thirty metre mesh into the
        // seventy metre cannon. Networked like the pose, and the
        // console's join replay re-sends it to late joiners, so the
        // room sees the same giant gun you do.
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, assetId,
                Vector3.one * Bfg10kScale);

        // Solid a second later - after any destroycolliders sweep
        // queued ahead of it - so you can walk up and climb it.
        CoroutineManager.Instance.StartCoroutine(Bfg10kFitColliders());
    }

    // Register a beam-scoped object with its born time. Everything
    // that hangs in the room from a beam (sheath, core, surge, wall
    // flare, impact pool) goes through here.
    private static void TrackBfg10kFx(GameObject obj)
    {
        bfg10kBeams.Add(obj);
        bfg10kFxBorn[obj] = Time.time;
    }

    // Orphan sweep - the safety net under every beam coroutine. The
    // coroutines clean up after themselves, but one killed outright
    // (its CoroutineManager destroyed on a scene change, a thrown
    // frame) strands its sheath in the world for good, and a
    // stranded green sheath paints the sky with nobody left to fade
    // it. Anything tracked here older than four seconds - the
    // longest beam life is two and a half - dies here no matter
    // what stopped its coroutine.
    private static void SweepBfg10kFx()
    {
        if (bfg10kFxBorn.Count == 0)
            return;

        List<GameObject> stale = null;

        foreach (KeyValuePair<GameObject, float> entry in bfg10kFxBorn)
        {
            // A fake-null key is an object something else already
            // destroyed - its born entry is garbage either way.
            if (entry.Key == null || Time.time - entry.Value > 4f)
                (stale ??= new List<GameObject>()).Add(entry.Key);
        }

        if (stale == null)
            return;

        foreach (GameObject obj in stale)
        {
            bfg10kFxBorn.Remove(obj);
            bfg10kBeams.Remove(obj);

            if (obj != null)
                Object.Destroy(obj);
        }
    }

    // One line from Console's Update: the right stick re-aims the
    // standing gun, keyboard M starts the same ten second charge A
    // does (the PC test trigger), the A edge starts a charge, the orb
    // swells with the clock, and ten seconds flat the gun fires
    // itself - the BFG 9000's tick shape with a slower trigger on
    // the end. The beam coroutines own their own geometry.
    // Signature of everything the BFG currently has in the room,
    // logged only when it CHANGES - so the log shows the exact
    // lifecycle (orb born, charge dropped, beam born, beam swept)
    // without spamming, and proves whether anything is still alive
    // while the screen is green.
    private static string bfg10kLastState;

    public static void Bfg10kTick()
    {
        // Safety net FIRST, before any state check: orphans die
        // here even when the gun is gone or the id was reset.
        SweepBfg10kFx();

        // The fire's panel pop runs on its own clock, before any
        // early return, so a gun removed mid-flash still settles.
        Bfg10kFlashTick();

        string state = "orb=" + (bfg10kOrb != null) +
                       " charging=" + bfg10kCharging +
                       " fx=" + bfg10kFxBorn.Count +
                       " flash=" + (ssgFlash != null);

        if (state != bfg10kLastState)
        {
            bfg10kLastState = state;
            UnityEngine.Debug.Log("[RIFTIX] BFG10k state " + state);
        }

        if (bfg10kAssetId < 0)
        {
            if (bfg10kCharging)
                DropBfg10kCharge();

            return;
        }

        bool gunAlive = Alive(bfg10kAssetId);

        bool aDown;

        try
        {
            aDown = ControllerInputPoller.instance.rightControllerPrimaryButton;
        }
        catch
        {
            aDown = false;
        }

        bool fresh = aDown && !bfg10kAWasDown;
        bfg10kAWasDown = aDown;

        // Gun gone (remove, room change) or the admin right gone: the
        // charge dies with them rather than firing from a dead id.
        if (!gunAlive || !HamburburData.LocalAdminAccess)
        {
            if (bfg10kCharging)
                DropBfg10kCharge();

            return;
        }

        // PC test trigger: keyboard M runs the SAME ten second
        // charge A does - the orb swells, then it fires itself at
        // ten seconds flat. Mid-charge a second press does nothing;
        // the charge is already running.
        if (UnityInput.Current.GetKeyDown(KeyCode.M) && !bfg10kCharging)
            Bfg10kStartCharge();

        // Right stick turns the turret to aim - a no-op with the
        // stick in its centre band, so the charge logic below is
        // untouched either way.
        Bfg10kAimTick();

        if (!bfg10kCharging)
        {
            if (fresh)
                Bfg10kStartCharge();

            return;
        }

        float t = (Time.time - bfg10kChargeStart) / Bfg10kChargeTime;

        Bfg10kGrowOrb(t);
        Bfg10kLockHudTick(t);
        Bfg10kChargePanels(t);

        // Auto-fire: no second press, ten seconds flat.
        if (t >= 1f)
            Bfg10kFire();
    }

    // The right stick sweeps the gun: X yaws it, Y pitches the
    // barrel. The first throw after a (re)plant captures the turret
    // line (the prefab's Pivot child names it in root-local space,
    // the remembered pose puts it in the world) and locks the
    // pedestal's planted pose beside it; from then on every frame
    // advances yaw and pitch, slides the root so that line stays put
    // in THREE dimensions, re-imposes the base's pose so the foot
    // never follows, applies the result locally for instant
    // feedback, and flushes it to the room on the throttle.
    // Releasing both sticks flushes whatever the throttle held back
    // so the room settles on the exact final aim.
    private static void Bfg10kAimTick()
    {
        float x;
        float y;

        try
        {
            Vector2 stick = ControllerInputPoller.instance.rightControllerPrimary2DAxis;
            x = stick.x;
            y = stick.y;
        }
        catch
        {
            x = 0f;
            y = 0f;
        }

        bool turn = Mathf.Abs(x) >= Bfg10kAimDead;
        bool nod  = Mathf.Abs(y) >= Bfg10kAimDead;

        if (!turn && !nod)
        {
            if (bfg10kAimDirty && Time.time - bfg10kAimSentAt >= Bfg10kAimSendGap)
                SendBfg10kPose();

            return;
        }

        // Not planted yet: the pose - and the base capture that has
        // to match it - belongs to a plant that has not run, and
        // aiming now would drag the gun out to the default origin.
        if (!bfg10kPlaced)
            return;

        Transform gun = GTConsole.ConsoleAssets[bfg10kAssetId].AssetObject.transform;

        if (!bfg10kAimSet)
        {
            Transform pivot = gun.Find("Pivot");

            // The pivot's LOCAL offset is in prefab units; the root
            // carries the scale, so the world offset the slide
            // arithmetic needs is that times Bfg10kScale. FULL three
            // components now: x and z hold the rotor point through
            // the yaw as always, and y lets the pitch solve against
            // the same point instead of dragging the foot with it.
            bfg10kAimPivot = pivot != null
                    ? pivot.localPosition * Bfg10kScale
                    : Vector3.zero;

            bfg10kYaw   = bfg10kPlacedRot.eulerAngles.y;
            bfg10kPitch = 0f;

            bfg10kAimAxis = bfg10kPlacedPos +
                            Quaternion.Euler(0f, bfg10kYaw, 0f) * bfg10kAimPivot;

            // The pedestal's pose, captured while the root still
            // sits exactly where the plant put it - the first move
            // of the root happens below, after this.
            Bfg10kCaptureBase(gun);

            bfg10kAimSet = true;
        }

        if (turn)
            bfg10kYaw = Mathf.Repeat(bfg10kYaw + x * Bfg10kAimSpeed * Time.deltaTime, 360f);

        // Stick up pitches the muzzle skyward: a POSITIVE X rotation
        // tips +Z down, so the angle falls as y rises. Clamped to a
        // sensible arc - forty-five up, twenty-five down.
        if (nod)
            bfg10kPitch = Mathf.Clamp(bfg10kPitch - y * Bfg10kAimPitchSpeed * Time.deltaTime,
                                      Bfg10kPitchMin, Bfg10kPitchMax);

        Quaternion rot = Quaternion.Euler(bfg10kPitch, bfg10kYaw, 0f);
        Vector3    pos = bfg10kAimAxis - rot * bfg10kAimPivot;

        bfg10kPlacedPos = pos;
        bfg10kPlacedRot = rot;
        bfg10kAimDirty  = true;

        gun.SetPositionAndRotation(pos, rot);

        // The foot stays planted no matter what the root just did.
        Bfg10kPinBase();

        if (Time.time - bfg10kAimSentAt >= Bfg10kAimSendGap)
            SendBfg10kPose();
    }

    // The base lock: find the pedestal groups under the gun, hold
    // their world pose from the moment of the first throw, and
    // re-impose it every frame the root is re-aimed. A missing
    // group is simply not locked (counted in the log, so a renamed
    // part in a future bundle shows up there instead of silently
    // spinning).
    private static void Bfg10kCaptureBase(Transform gun)
    {
        List<Transform> parts = new();
        List<Vector3>   pos   = new();
        List<Quaternion> rot  = new();

        foreach (string name in Bfg10kBaseNames)
        {
            Transform part = Bfg10kFindDeep(gun, name);

            if (part == null)
                continue;

            parts.Add(part);
            pos.Add(part.position);
            rot.Add(part.rotation);
        }

        bfg10kBaseT = parts.ToArray();
        bfg10kBaseP = pos.ToArray();
        bfg10kBaseR = rot.ToArray();

        UnityEngine.Debug.Log("[RIFTIX] BFG10k base locked parts=" + bfg10kBaseT.Length +
                "/" + Bfg10kBaseNames.Length);
    }

    private static void Bfg10kPinBase()
    {
        if (bfg10kBaseT == null)
            return;

        for (int i = 0; i < bfg10kBaseT.Length; i++)
        {
            if (bfg10kBaseT[i] != null)
                bfg10kBaseT[i].SetPositionAndRotation(bfg10kBaseP[i], bfg10kBaseR[i]);
        }
    }

    private static Transform Bfg10kFindDeep(Transform root, string name)
    {
        if (root.name == name)
            return root;

        for (int i = 0; i < root.childCount; i++)
        {
            Transform hit = Bfg10kFindDeep(root.GetChild(i), name);

            if (hit != null)
                return hit;
        }

        return null;
    }

    private static void SendBfg10kPose()
    {
        bfg10kAimSentAt = Time.time;
        bfg10kAimDirty  = false;

        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, bfg10kAssetId, bfg10kPlacedPos);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, bfg10kAssetId, bfg10kPlacedRot);
    }

    // How much of a beam's green sheath the camera is allowed to
    // see. Riding inside (or right beside) a three metre green tube
    // painted the WHOLE screen solid green and read as a bug rather
    // than a blast, so the alpha falls off with distance to the
    // beam line: full sheath a couple of widths away, nothing once
    // the camera is inside the tube - the white core still shows
    // from in there, and from a distance nothing changed.
    // Where the eye is, resolved once and re-checked only when the
    // cached source dies. Camera.main is the right answer whenever it
    // gives one - but a rig that leaves the camera untagged answers
    // null FOREVER, and the fade used to read that as "no fade", i.e.
    // full alpha. Every distance fade in the BFG was therefore a
    // no-op and the beam washed the screen green however much was
    // tuned. The chain now runs main camera -> the local rig's own
    // head (always there in GT, and exactly the eye) -> any enabled
    // camera, and a caller that still gets nothing HIDES the surface
    // instead of showing it at full strength.
    private static Camera bfg10kEyeCam;
    private static bool   bfg10kEyeLogged;

    private static bool Bfg10kEye(out Vector3 eye)
    {
        Camera cam = Camera.main;

        if (cam != null)
        {
            eye = cam.transform.position;

            if (!bfg10kEyeLogged)
            {
                bfg10kEyeLogged = true;
                UnityEngine.Debug.Log("[RIFTIX] BFG10k fade eye = Camera.main '" + cam.name + "'");
            }

            return true;
        }

        VRRig rig = VRRig.LocalRig;

        if (rig != null && rig.headMesh != null)
        {
            eye = rig.headMesh.transform.position;

            if (!bfg10kEyeLogged)
            {
                bfg10kEyeLogged = true;
                UnityEngine.Debug.Log("[RIFTIX] BFG10k fade eye = local rig head " +
                        "(Camera.main answered NULL)");
            }

            return true;
        }

        // Last resort: any live camera, found once and reused.
        if (bfg10kEyeCam == null)
        {
            foreach (Camera candidate in Camera.allCameras)
            {
                if (candidate != null && candidate.isActiveAndEnabled)
                {
                    bfg10kEyeCam = candidate;
                    break;
                }
            }
        }

        if (bfg10kEyeCam != null)
        {
            eye = bfg10kEyeCam.transform.position;

            if (!bfg10kEyeLogged)
            {
                bfg10kEyeLogged = true;
                UnityEngine.Debug.Log("[RIFTIX] BFG10k fade eye = fallback camera '" +
                        bfg10kEyeCam.name + "' (Camera.main and local rig both NULL)");
            }

            return true;
        }

        eye = default;

        if (!bfg10kEyeLogged)
        {
            bfg10kEyeLogged = true;
            UnityEngine.Debug.Log("[RIFTIX] BFG10k fade eye = NONE, beam surfaces stay hidden");
        }

        return false;
    }

    // The glow strip, BOILED: four frames of the same soft
    // silhouette with streaky noise rolled one lattice cell per
    // cycle, so the energy visibly races from muzzle to target
    // while the baked shape (cross-section, end fades) never
    // moves. Swapped frame by frame in the beam loops - the
    // sprite shaders ignore texture offsets, so the animation
    // lives in the frames themselves. This is the difference
    // between a smooth gradient (the AI look) and turbulent
    // energy: real beams never sit still.
    private static Texture2D[] bfg10kStripFrames;

    private static Texture2D[] Bfg10kStripFrames()
    {
        if (bfg10kStripFrames == null)
            bfg10kStripFrames = Bfg10kBuildFrames(true);

        return bfg10kStripFrames;
    }

    // The round glow boiled the same way - noise drifting up
    // through the halo and the floor pool instead of a dead
    // radial gradient.
    private static Texture2D[] bfg10kGlowFrames;

    private static Texture2D[] Bfg10kGlowFrames()
    {
        if (bfg10kGlowFrames == null)
            bfg10kGlowFrames = Bfg10kBuildFrames(false);

        return bfg10kGlowFrames;
    }

    // One step of the boil: cycle the material through the frames
    // at fifteen steps a second - independent of the display
    // rate, so a 90 Hz headset and a 60 Hz window flow the same.
    // The phase slides a material off its neighbours', so two
    // layers of the same texture never move in lockstep.
    private static void Bfg10kBoil(Material mat, Texture2D[] frames, int phase = 0)
    {
        if (mat == null || frames == null || frames.Length == 0)
            return;

        mat.mainTexture = frames[((int)(Time.time * 15f) + phase) % frames.Length];
    }

    // Real UV flow under the boil: URP Unlit honours _BaseMap_ST,
    // so the strip SLIDES down the line while the frames swap on
    // top - two speeds of motion at once, which is what running
    // energy looks like instead of a texture wobbling in place.
    // Absolute from Time.time, so every display rate agrees.
    private static void Bfg10kScroll(Material mat, float speed)
    {
        if (mat == null || !mat.HasProperty("_BaseMap"))
            return;

        mat.SetTextureOffset("_BaseMap", new Vector2(0f, -Time.time * speed));
    }

    // strip = beam/feed cross-section with end fades baked in;
    // round = radial body for the halo and the pool. Noise rolls
    // UP the texture by one lattice cell per four-frame cycle -
    // seamless because the lattice wraps - and the floor of the
    // noise (0.45) keeps the glow from ever breaking apart.
    private static Texture2D[] Bfg10kBuildFrames(bool strip)
    {
        const int size   = 128;
        const int frames = 4;

        Texture2D[] built  = new Texture2D[frames];
        Color[]     pixels = new Color[size * size];

        float[,] latA = Bfg10kLattice(8);
        float[,] latB = Bfg10kLattice(24);

        for (int f = 0; f < frames; f++)
        {
            Texture2D tex = new(size, size, TextureFormat.RGBA32, false);

            // REPEAT, not Clamp: the strip scrolls with an offset
            // that grows with the clock, and Clamp pins the UV to
            // the faded edge row (alpha 0) - which is why the sheath
            // and inner line never showed.
            tex.wrapMode = TextureWrapMode.Repeat;

            float shift = (float)f / frames;

            for (int y = 0; y < size; y++)
            {
                float v  = y / (size - 1f);
                float av = 1f;

                if (strip)
                {
                    float end = Mathf.Clamp01(Mathf.Min(v, 1f - v) / 0.05f);
                    av = end * end * (3f - 2f * end);
                }

                for (int x = 0; x < size; x++)
                {
                    float u  = x / (size - 1f);
                    float au;

                    if (strip)
                    {
                        float d = Mathf.Abs(u - 0.5f) * 2f;
                        float q = Mathf.Clamp01((d - 0.45f) / 0.55f);
                        au = 1f - q * q * (3f - 2f * q);
                    }
                    else
                    {
                        float d = Mathf.Sqrt((u - 0.5f) * (u - 0.5f)
                                           + (v - 0.5f) * (v - 0.5f)) * 2f;
                        float q = Mathf.Clamp01((d - 0.4f) / 0.6f);
                        au = 1f - q * q * (3f - 2f * q);
                    }

                    // Streaks stretched along the flow (coarse
                    // octave), fine turbulence under it. The minus
                    // sign sends the pattern toward the TARGET.
                    float n = Bfg10kNoiseAt(latA, 8,
                                    u * (strip ? 2f : 5f),
                                    v * (strip ? 10f : 5f) - shift) * 0.65f
                            + Bfg10kNoiseAt(latB, 24,
                                    u * (strip ? 6f : 14f),
                                    v * (strip ? 24f : 14f) - shift * 2f) * 0.35f;

                    pixels[y * size + x] =
                            new Color(1f, 1f, 1f, au * av * Mathf.Lerp(0.45f, 1f, n));
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            built[f] = tex;
        }

        return built;
    }

    // SOLID plasma frames: the same rolling lattice noise, but in
    // RGB at full alpha. Opaque surfaces - the beam's white core,
    // the orb's heart - carry these, so they BOIL instead of being
    // painted flat. Grey runs 0.68..1, which is turbulence you can
    // see without the core ever going dark - and the floor high
    // enough that the boiling never dips into dirty grey blocks.
    private static Texture2D[] bfg10kPlasmaFrames;

    private static Texture2D[] Bfg10kPlasmaFrames()
    {
        if (bfg10kPlasmaFrames != null)
            return bfg10kPlasmaFrames;

        const int size   = 128;
        const int frames = 4;

        Texture2D[] built  = new Texture2D[frames];
        Color[]     pixels = new Color[size * size];

        float[,] latA = Bfg10kLattice(8);
        float[,] latB = Bfg10kLattice(24);

        for (int f = 0; f < frames; f++)
        {
            Texture2D tex = new(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;

            float shift = (float)f / frames;

            for (int y = 0; y < size; y++)
            {
                float v = y / (size - 1f);

                for (int x = 0; x < size; x++)
                {
                    float u = x / (size - 1f);

                    float n = Bfg10kNoiseAt(latA, 8,
                                    u * 3f, v * 7f - shift) * 0.65f
                            + Bfg10kNoiseAt(latB, 24,
                                    u * 9f, v * 21f - shift * 2f) * 0.35f;

                    float g = Mathf.Lerp(0.68f, 1f, n);

                    pixels[y * size + x] = new Color(g, g, g, 1f);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            built[f] = tex;
        }

        bfg10kPlasmaFrames = built;
        return bfg10kPlasmaFrames;
    }

    // A wrapped lattice of random values: the noise reads it with
    // modulo indices, so every frame can sample at a shifted
    // offset and loop back to the first without a seam.
    private static float[,] Bfg10kLattice(int n)
    {
        float[,] grid = new float[n, n];

        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                grid[x, y] = UnityEngine.Random.value;

        return grid;
    }

    // Bilinear value noise with smoothsteped edges, sampled off a
    // wrapped lattice - cheap, tileable, and enough structure to
    // read as turbulence rather than static.
    private static float Bfg10kNoiseAt(float[,] grid, int n, float x, float y)
    {
        float fx = x - Mathf.Floor(x);
        float fy = y - Mathf.Floor(y);
        int   x0 = ((Mathf.FloorToInt(x) % n) + n) % n;
        int   y0 = ((Mathf.FloorToInt(y) % n) + n) % n;
        int   x1 = (x0 + 1) % n;
        int   y1 = (y0 + 1) % n;

        float sx = fx * fx * (3f - 2f * fx);
        float sy = fy * fy * (3f - 2f * fy);

        return Mathf.Lerp(
                Mathf.Lerp(grid[x0, y0], grid[x1, y0], sx),
                Mathf.Lerp(grid[x0, y1], grid[x1, y1], sx), sy);
    }

    // Round version of the strip: solid to just past the middle,
    // smooth to nothing at the rim - a glow with a hot body and NO
    // silhouette edge. Everything that should read as light rather
    // than an object carries it: the orb's halo, the floor pool,
    // the sparks.
    private static Texture2D bfg10kGlowTex;

    private static Texture2D Bfg10kGlowTexture()
    {
        if (bfg10kGlowTex != null)
            return bfg10kGlowTex;

        const int size = 128;
        bfg10kGlowTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        // Repeat: the feed line and every scrolled layer sample this
        // with a moving offset - Clamp would freeze them on the
        // faded rim (alpha 0) after a second of charge.
        bfg10kGlowTex.wrapMode = TextureWrapMode.Repeat;

        float centre = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt(((x - centre) * (x - centre))
                                   + ((y - centre) * (y - centre))) / centre;
                float f = Mathf.Clamp01((d - 0.4f) / 0.6f);
                float a = 1f - f * f * (3f - 2f * f);

                bfg10kGlowTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }

        bfg10kGlowTex.Apply();

        return bfg10kGlowTex;
    }

    // Two crossed quads carrying that strip on ONE shared material,
    // so the camera fade drives both at once. Each quad's local Y
    // runs down the beam (the gradient falls ACROSS the tube), and
    // the pair is rolled a quarter turn apart so every viewing
    // angle sees one face-on - the sprite shader draws both sides.
    private static void Bfg10kMakeGlow(GameObject glow, Material sheathMat,
            float width, float length)
    {
        for (int i = 0; i < 2; i++)
        {
            GameObject plane = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(plane.GetComponent<Collider>());
            plane.transform.SetParent(glow.transform, false);
            plane.transform.localRotation = i == 0
                    ? Quaternion.Euler(90f, 0f, 0f)
                    : Quaternion.AngleAxis(90f, Vector3.forward) * Quaternion.Euler(90f, 0f, 0f);
            plane.transform.localScale = new Vector3(width, length, 1f);

            Renderer renderer = plane.GetComponent<Renderer>();

            if (renderer != null)
                SetFxMaterial(renderer, sheathMat);
        }
    }

    // Both crossed quads resize together: width across the tube,
    // length down it.
    private static void Bfg10kSizeGlow(Transform glow, float width, float length)
    {
        if (glow == null)
            return;

        foreach (Transform child in glow)
            child.localScale = new Vector3(width, length, 1f);
    }

    private static void Bfg10kFadeSheath(Material sheath, Vector3 from, Vector3 to,
            float width, float alpha)
    {
        if (sheath == null)
            return;

        // Fail SAFE: with no eye to measure from the surface stays
        // invisible. Falling back to full alpha here is exactly what
        // painted the screen green.
        float fade = 0f;

        if (Bfg10kEye(out Vector3 eye))
        {
            Vector3 span  = to - from;
            float   len2  = span.sqrMagnitude;
            float   t     = len2 > 0.0001f
                                    ? Mathf.Clamp01(Vector3.Dot(eye - from, span) / len2)
                                    : 0f;
            float   dist  = len2 > 0.0001f
                                    ? Vector3.Distance(eye, from + span * t)
                                    : Vector3.Distance(eye, from);

            // Zero at the tube's surface, full once the camera is
            // three and a half widths clear of it - a deliberately
            // wide kill zone: a beam seen from point blank painted
            // the whole sky solid green.
            fade = Mathf.Clamp01((dist - width) / (width * 2.5f + 0.0001f));
        }

        Color baseColour = sheath.color;
        sheath.color = new Color(baseColour.r, baseColour.g, baseColour.b, alpha * fade);
    }

    // A pressed: the charge begins. The orb is born on the muzzle
    // child so it swells right at the standing gun's aperture, and
    // the hand buzzes once so the start is felt as well as seen.
    private static void Bfg10kStartCharge()
    {
        Transform gun = GTConsole.ConsoleAssets[bfg10kAssetId].AssetObject.transform;

        bfg10kCharging    = true;
        bfg10kChargeStart = Time.time;

        // The lock plate lights with the charge; the tick below keeps
        // it facing the eye from here on.
        Bfg10kLockHudShow();

        // The charge object is an EMPTY transform: the light and
        // the VFX ride it, the plasma is all children. A
        // full-size white sphere here read as a beach ball - the
        // hot core is a small child now, so the ball is mostly
        // glow with a white heart instead of the other way round.
        GameObject orb = new("RIFTIX_Bfg10kCharge");

        Transform muzzle = gun.Find("Muzzle");

        if (muzzle != null)
        {
            orb.transform.SetParent(muzzle, false);
        }
        else
        {
            orb.transform.SetParent(gun, false);
            orb.transform.localPosition = Vector3.forward * Bfg10kMuzzleFallback;
        }

        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(core.GetComponent<Collider>());
        core.name = "RIFTIX_Bfg10kCore";
        core.transform.SetParent(orb.transform, false);
        core.transform.localScale = Vector3.one * 0.42f;

        Renderer coreRenderer = core.GetComponent<Renderer>();

        if (coreRenderer != null)
        {
            Material material = FinaleOpaqueMaterial(new Color(0.85f, 1f, 0.9f));

            if (material != null)
            {
                // The heart carries rolling plasma frames, so the
                // middle of the charge CHURNS instead of sitting
                // there as a smooth white ball.
                material.mainTexture = Bfg10kPlasmaFrames()[0];
                SetFxMaterial(coreRenderer, material);

                bfg10kOrbCoreMat = material;
            }
        }

        Light light = orb.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = new Color(0.45f, 1f, 0.5f);
        light.range     = 1f;
        light.intensity = 1f;
        light.shadows   = LightShadows.None;

        bfg10kOrb      = orb;
        bfg10kOrbLight = light;

        // Three white jolts crawling over the plasma: thin
        // segments lying RADIAL on the sphere that snap to fresh
        // spots, angles and lengths nine times a second -
        // electricity arcing off the ball, not a smooth balloon.
        bfg10kOrbArcs    = new GameObject[3];
        bfg10kOrbArcMats = new Material[3];

        for (int i = 0; i < bfg10kOrbArcs.Length; i++)
        {
            GameObject arc = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(arc.GetComponent<Collider>());
            arc.name = "RIFTIX_Bfg10kOrbArc";
            arc.transform.SetParent(orb.transform, false);

            Renderer arcRenderer = arc.GetComponent<Renderer>();
            Material  arcMat     = arcRenderer != null
                    ? FinaleTransparentMaterial(new Color(0.95f, 1f, 1f, 0.9f), true) : null;

            if (arcMat != null)
                SetFxMaterial(arcRenderer, arcMat);
            else
            {
                Object.Destroy(arc);
                arc = null;
            }

            bfg10kOrbArcs[i]    = arc;
            bfg10kOrbArcMats[i] = arcMat;
        }

        // The halo: a soft radial glow billboarded onto the eye and
        // sized off the orb's own swell. The old look was a solid
        // green sphere - a hard silhouette from every angle, the
        // tell-tale "primitive ball" read. This has no edge at all:
        // the core sphere occludes its middle, so what shows is the
        // glow spilling around the white centre.
        GameObject halo = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(halo.GetComponent<Collider>());
        halo.name = "RIFTIX_Bfg10kHalo";
        halo.transform.SetParent(orb.transform, false);

        Renderer haloRenderer = halo.GetComponent<Renderer>();

        if (haloRenderer != null)
        {
            Material haloMat = FinaleTransparentMaterial(new Color(0.2f, 1f, 0.35f, 0.6f), true);

            if (haloMat != null)
            {
                haloMat.mainTexture = Bfg10kGlowFrames()[0];
                SetFxMaterial(haloRenderer, haloMat);

                bfg10kOrbHalo    = halo;
                bfg10kOrbHaloMat = haloMat;
            }
            else
            {
                Object.Destroy(halo);
            }
        }

        // The BLOOM and the LENS SPIKE: the two layers a game
        // charge has that a bare sphere does not - a wide soft skirt
        // of light spilling well past the body, and a four-point
        // star crossing it. Both billboards onto the eye in GrowOrb
        // and grow with the clock.
        GameObject bloom = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(bloom.GetComponent<Collider>());
        bloom.name = "RIFTIX_Bfg10kBloom";
        bloom.transform.SetParent(orb.transform, false);

        Renderer bloomRenderer = bloom.GetComponent<Renderer>();

        if (bloomRenderer != null)
        {
            Material bloomMat = FinaleTransparentMaterial(new Color(0.35f, 1f, 0.45f, 0.3f), true);

            if (bloomMat != null)
            {
                bloomMat.mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(bloomRenderer, bloomMat);

                bfg10kOrbBloom    = bloom;
                bfg10kOrbBloomMat = bloomMat;
            }
            else
            {
                Object.Destroy(bloom);
            }
        }

        GameObject star = new("RIFTIX_Bfg10kStar");
        star.transform.SetParent(orb.transform, false);

        Material starMat = FinaleTransparentMaterial(new Color(0.7f, 1f, 0.75f, 0.6f), true);

        if (starMat != null)
        {
            starMat.mainTexture = Bfg10kGlowTexture();

            for (int i = 0; i < 2; i++)
            {
                GameObject spike = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Object.Destroy(spike.GetComponent<Collider>());
                spike.name = "RIFTIX_Bfg10kSpike";
                spike.transform.SetParent(star.transform, false);

                // Scaled, not rotated: a child rotated ninety
                // degrees would inherit the parent's thin axis on
                // its long one and collapse to a stub.
                spike.transform.localScale = i == 0
                        ? new Vector3(1f, 0.08f, 1f)
                        : new Vector3(0.08f, 1f, 1f);

                Renderer spikeRenderer = spike.GetComponent<Renderer>();

                if (spikeRenderer != null)
                    SetFxMaterial(spikeRenderer, starMat);
                else
                    Object.Destroy(spike);
            }

            bfg10kOrbStar    = star;
            bfg10kOrbStarMat = starMat;
        }
        else
        {
            Object.Destroy(star);
        }

        // Charge VFX, both parented to the orb so one Destroy takes
        // the lot: a pulse ring that rolls off the orb twice a
        // second, and green sparks that crackle around it. The clock
        // ramps both in GrowOrb - a few sparks at the start, a
        // storm by the last second.
        GameObject pulse = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(pulse.GetComponent<Collider>());
        pulse.name = "RIFTIX_Bfg10kPulse";
        pulse.transform.SetParent(orb.transform, false);

        Renderer pulseRenderer = pulse.GetComponent<Renderer>();

        if (pulseRenderer != null)
        {
            Material pulseMat = FinaleTransparentMaterial(new Color(0.5f, 1f, 0.55f, 0.45f), true);

            // The wavefront band: the ripple reads as a RING
            // expanding off the orb, not a hard-edged shell sphere
            // - billboarded onto the eye in GrowOrb.
            if (pulseMat != null)
                pulseMat.mainTexture = GetShockwaveTexture();

            if (pulseMat != null)
            {
                SetFxMaterial(pulseRenderer, pulseMat);

                bfg10kOrbPulse    = pulse;
                bfg10kOrbPulseMat = pulseMat;
            }
            else
            {
                Object.Destroy(pulse);
            }
        }

        GameObject sparksGo = new("RIFTIX_Bfg10kSparks");

        // Parented to the MUZZLE, not the orb: a particle shape
        // inherits its transform's scale, and the orb swells wide,
        // which turned the authored spark sizes into a huge green
        // cloud hanging in the sky. Riding the muzzle instead means
        // the sparks scale exactly ONCE - with the gun, never with
        // the orb's own swell - so a seventy metre cannon throws a
        // two metre swarm instead of a bead. They outlive the orb's
        // transform this way, so DropBfg10kCharge destroys them
        // explicitly.
        sparksGo.transform.SetParent(muzzle != null ? muzzle : gun, false);

        ParticleSystem sparks = sparksGo.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule sparksMain = sparks.main;
        sparksMain.loop            = true;
        sparksMain.playOnAwake     = true;
        sparksMain.duration        = 1f;
        sparksMain.startLifetime   = new ParticleSystem.MinMaxCurve(0.25f, 0.7f);
        sparksMain.startSpeed      = new ParticleSystem.MinMaxCurve(0.8f, 3f);
        sparksMain.startSize       = new ParticleSystem.MinMaxCurve(0.04f, 0.12f);
        sparksMain.startColor      = new Color(0.6f, 1f, 0.55f, 0.95f);
        sparksMain.simulationSpace = ParticleSystemSimulationSpace.World;
        sparksMain.maxParticles    = 200;

        ParticleSystem.EmissionModule sparksEmission = sparks.emission;
        sparksEmission.rateOverTime = 0f;

        ParticleSystem.ShapeModule sparksShape = sparks.shape;
        sparksShape.shapeType = ParticleSystemShapeType.Sphere;
        sparksShape.radius    = 0.35f;

        ParticleSystemRenderer sparksRenderer = sparks.GetComponent<ParticleSystemRenderer>();

        if (sparksRenderer != null)
        {
            Material sparkMat = FinaleTransparentMaterial(new Color(0.65f, 1f, 0.6f, 0.95f), true);

            // Round soft sparks, not little green SQUARES: the
            // default particle quad with no texture is a flat box,
            // which is half of why the charge read as fake.
            if (sparkMat != null)
            {
                sparkMat.mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(sparksRenderer, sparkMat);
            }
        }

        bfg10kOrbSparks = sparks;

        // The charge POOLS on the floor: a flat green disc under the
        // cannon that spreads and brightens with the clock (ramped
        // in GrowOrb). World-parented on purpose - aiming the gun
        // mid-charge must not drag the pool off the spot - and sized
        // off the plant's own ground height. The fade measures from
        // the eye, so it dims under your feet instead of painting
        // the floor (or the screen) green.
        GameObject disc = null;
        Material discMat = null;

        if (bfg10kPlaced)
        {
            disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(disc.GetComponent<Collider>());
            disc.name = "RIFTIX_Bfg10kDisc";
            disc.transform.position = new Vector3(bfg10kPlantPos.x, bfg10kGroundY + 0.3f,
                                                   bfg10kPlantPos.z);

            Renderer discRenderer = disc.GetComponent<Renderer>();

            if (discRenderer != null)
            {
                discMat = FinaleTransparentMaterial(new Color(0.2f, 1f, 0.3f, 0.25f), true);

                // Soft-edged pool: the flat cylinder disc had a hard
                // circle burned into the floor. The boiled round
                // glow fades it out at the rim AND keeps the light
                // under the cannon churning instead of sitting
                // there as a dead gradient.
                if (discMat != null)
                    discMat.mainTexture = Bfg10kGlowFrames()[0];

                if (discMat != null)
                    SetFxMaterial(discRenderer, discMat);
                else
                {
                    Object.Destroy(disc);
                    disc = null;
                }
            }
        }

        bfg10kDisc    = disc;
        bfg10kDiscMat = discMat;

        // The feed line: energy racing along the gun's spine toward
        // the muzzle as the charge climbs - born at the tail, its
        // far end pushed forward by the clock in GrowOrb until it
        // meets the orb at the mouth. Parented to the GUN so it
        // aims with the barrel, and hung just above the highest
        // metal (top found off the renderers at runtime) so nothing
        // occludes it. Two crossed quads on the soft strip texture,
        // not a hard cube - same treatment as the beams, same
        // reason: a stretched cube shows box edges from every angle.
        GameObject feed = new("RIFTIX_Bfg10kFeed");
        feed.transform.SetParent(gun, false);

        Vector3 mouthLocal = muzzle != null
                                     ? muzzle.localPosition
                                     : Vector3.forward * Bfg10kMuzzleFallback;

        float topLocal = mouthLocal.y;

        foreach (Renderer r in gun.GetComponentsInChildren<Renderer>())
        {
            float localTop = gun.InverseTransformPoint(
                    new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z)).y;

            if (localTop > topLocal)
                topLocal = localTop;
        }

        bfg10kFeedMouth = mouthLocal;
        bfg10kFeedStart = mouthLocal.z - Bfg10kMeshLen * 0.98f;
        bfg10kFeedTop   = new Vector3(mouthLocal.x, topLocal + 0.6f, 0f);

        Material feedMat = FinaleTransparentMaterial(new Color(0.3f, 1f, 0.35f, 0.55f), true);

        if (feedMat != null)
        {
            feedMat.mainTexture = Bfg10kStripFrames()[0];
            Bfg10kMakeGlow(feed, feedMat, 0.7f, 1f);
        }
        else
        {
            Object.Destroy(feed);
            feed = null;
        }

        bfg10kFeed    = feed;
        bfg10kFeedMat = feedMat;

        Bfg10kGrowOrb(0f);

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger != null)
            tagger.StartVibration(false, 0.35f, 0.12f);

        NotifiLib.SendNotification("BFG 10000 charging... it fires itself in ten seconds.");
    }

    // The orb over the ten seconds: swells from a bead past five
    // metres, lights harder as it goes, and pulses faster near the
    // end so the last seconds read as "about to go".
    private static void Bfg10kGrowOrb(float t)
    {
        if (bfg10kOrb == null)
            return;

        float k      = Mathf.Clamp01(t);
        float swell  = Mathf.Lerp(Bfg10kOrbMin, Bfg10kOrbMax, k * k);
        float pulse  = 1f + 0.06f * Mathf.Sin(Time.time * (6f + 14f * k));

        bfg10kOrb.transform.localScale = Vector3.one * (swell * pulse);

        if (bfg10kOrbLight != null)
        {
            // Bright enough to light the GUN green as it swells -
            // not the whole map: the old 9/18 threw green light over
            // everything within eighteen metres of the muzzle. The
            // flicker wakes up over the last seconds so the final
            // moments read as "about to go".
            float flicker = 1f + (k * k) * 0.8f *
                                    (Mathf.PerlinNoise(Time.time * 24f, 1.7f) - 0.5f);

            // The orb sits thirty-six metres out now, so its
            // light has to reach as far as the gun is big or the
            // charge would read as a pinprick from where you stand:
            // range rides the scale outright, intensity with it, and
            // the flicker multiplies on top.
            bfg10kOrbLight.intensity = Mathf.Lerp(0.8f, 6f, k) * flicker * Bfg10kScale;
            bfg10kOrbLight.range     = Mathf.Lerp(3f, 14f, k) * Bfg10kScale;
        }

        // The sparks ramp with the clock: a few crackling at the
        // start, a storm by the last second, their swarm growing
        // with the orb itself.
        if (bfg10kOrbSparks != null)
        {
            ParticleSystem.EmissionModule emission = bfg10kOrbSparks.emission;
            emission.rateOverTime = Mathf.Lerp(6f, 45f, k);

            ParticleSystem.ShapeModule shape = bfg10kOrbSparks.shape;
            shape.radius = Mathf.Lerp(0.3f, 1.2f, k);
        }

        // The halo: billboarded onto the eye and breathing with the
        // charge - green fire climbing around the white core as the
        // clock runs out. The core sphere occludes the glow's middle
        // by depth, so what shows is the spill around the centre.
        if (bfg10kOrbHalo != null)
        {
            bfg10kOrbHalo.transform.localScale = Vector3.one * 2.2f;

            if (Bfg10kEye(out Vector3 haloEye))
            {
                Vector3 toEye = haloEye - bfg10kOrbHalo.transform.position;

                if (toEye.sqrMagnitude > 0.0001f)
                    bfg10kOrbHalo.transform.rotation = Quaternion.LookRotation(toEye.normalized);
            }

            if (bfg10kOrbHaloMat != null)
            {
                float haloRadius = bfg10kOrbHalo.transform.lossyScale.x * 0.5f;

                // The boil: turbulence drifting up through the
                // halo - a dead radial gradient is the AI tell,
                // churning plasma is the game look. Camera fade
                // like everything else here: standing inside the
                // glow dims it instead of washing the view green.
                // Boil only - no UV scroll: this is a radial glow,
                // and sliding its origin drags the bright centre
                // off the orb. The boil already animates it.
                Bfg10kBoil(bfg10kOrbHaloMat, Bfg10kGlowFrames());

                Bfg10kFadeSheath(bfg10kOrbHaloMat,
                        bfg10kOrbHalo.transform.position,
                        bfg10kOrbHalo.transform.position,
                        haloRadius, Mathf.Lerp(0.5f, 0.95f, k));
            }
        }

        // The heart boils: plasma frames crawling over the core so
        // the middle of the charge is churning light, not a smooth
        // white ball.
        if (bfg10kOrbCoreMat != null)
            Bfg10kBoil(bfg10kOrbCoreMat, Bfg10kPlasmaFrames());

        // The bloom: a wide soft skirt of light well past the body,
        // on the eye, breathing with the clock. This is the layer
        // that reads as LUMINOUS instead of as a sphere with a glow
        // behind it.
        if (bfg10kOrbBloom != null)
        {
            bfg10kOrbBloom.transform.localScale =
                    Vector3.one * Mathf.Lerp(3.6f, 5.6f, k);

            if (Bfg10kEye(out Vector3 bloomEye))
            {
                Vector3 toEye = bloomEye - bfg10kOrbBloom.transform.position;

                if (toEye.sqrMagnitude > 0.0001f)
                    bfg10kOrbBloom.transform.rotation =
                            Quaternion.LookRotation(toEye.normalized);
            }

            if (bfg10kOrbBloomMat != null)
            {
                Bfg10kBoil(bfg10kOrbBloomMat, Bfg10kGlowFrames(), 1);

                Bfg10kFadeSheath(bfg10kOrbBloomMat,
                        bfg10kOrbBloom.transform.position,
                        bfg10kOrbBloom.transform.position,
                        bfg10kOrbBloom.transform.lossyScale.x * 0.5f,
                        Mathf.Lerp(0.14f, 0.4f, k));
            }
        }

        // The lens spike: four points of light crossing the bloom.
        // It stretches faster than the body, so the last seconds
        // pull the charge into a cross.
        if (bfg10kOrbStar != null)
        {
            float reach = Mathf.Lerp(3.4f, 6.5f, k * k);

            bfg10kOrbStar.transform.localScale = Vector3.one * reach;

            if (Bfg10kEye(out Vector3 starEye))
            {
                Vector3 toEye = starEye - bfg10kOrbStar.transform.position;

                if (toEye.sqrMagnitude > 0.0001f)
                    bfg10kOrbStar.transform.rotation =
                            Quaternion.LookRotation(toEye.normalized);
            }

            if (bfg10kOrbStarMat != null)
            {
                // Width off the THIN axis of a spike, so the fade
                // measures the streak and not its reach.
                float starWidth = bfg10kOrbStar.transform.lossyScale.x * 0.08f * 0.5f;

                Bfg10kFadeSheath(bfg10kOrbStarMat,
                        bfg10kOrbStar.transform.position,
                        bfg10kOrbStar.transform.position,
                        starWidth, Mathf.Lerp(0.2f, 0.6f, k));
            }
        }

        // The jolts: fresh spot, angle, length and blink every
        // ninth of a second - they SNAP the way arcs do, crawling
        // over the plasma instead of sitting on it.
        if (bfg10kOrbArcs != null)
        {
            float snap = Mathf.Floor(Time.time * 9f);

            for (int i = 0; i < bfg10kOrbArcs.Length; i++)
            {
                GameObject arc = bfg10kOrbArcs[i];

                if (arc == null)
                    continue;

                Vector3 dir = new Vector3(
                        Mathf.PerlinNoise(snap * 1.7f, i * 21.3f) - 0.5f,
                        Mathf.PerlinNoise(snap * 1.7f + 40f, i * 21.3f) - 0.5f,
                        Mathf.PerlinNoise(snap * 1.7f + 80f, i * 21.3f) - 0.5f);

                if (dir.sqrMagnitude < 0.0001f)
                    dir = Vector3.up;

                dir.Normalize();

                // Just outside the unit sphere's surface, lying
                // along its own radius - current arcing OFF the
                // plasma, not a stripe painted across it.
                arc.transform.localPosition = dir * 0.52f;
                arc.transform.rotation      = Quaternion.LookRotation(dir);
                arc.transform.localScale = new Vector3(
                        0.05f, 0.05f,
                        Mathf.Lerp(0.25f, 0.85f,
                                Mathf.PerlinNoise(snap * 1.7f + 120f, i * 21.3f)));

                if (bfg10kOrbArcMats != null && bfg10kOrbArcMats[i] != null)
                {
                    float blink = Mathf.PerlinNoise(snap * 3.1f, i * 5.9f);

                    bfg10kOrbArcMats[i].color = new Color(0.95f, 1f, 1f,
                            Mathf.Lerp(0.35f, 0.95f, blink));
                }
            }
        }

        // The pulse shell: one wave rolling off the orb every half
        // second, fading as it expands - the classic charge-up ring.
        if (bfg10kOrbPulse != null)
        {
            float phase = Mathf.Repeat((Time.time - bfg10kChargeStart) * 2f, 1f);

            bfg10kOrbPulse.transform.localScale = Vector3.one * (1.1f + phase * 0.45f);

            // The ripple is a flat ring now, so it has to LOOK at
            // you: world rotation set every frame, parent-proof.
            if (Bfg10kEye(out Vector3 pulseEye))
            {
                Vector3 toEye = pulseEye - bfg10kOrbPulse.transform.position;

                if (toEye.sqrMagnitude > 0.0001f)
                    bfg10kOrbPulse.transform.rotation =
                            Quaternion.LookRotation(toEye.normalized);
            }

            if (bfg10kOrbPulseMat != null)
            {
                // Same camera fade as the beams, and a hard cap on
                // top of it: the shell used to reach twelve metres
                // across and, close up, painted the whole sky green
                // by itself. It now hugs the orb and stays faint -
                // a charge ripple, not a dome.
                float shellRadius = bfg10kOrbPulse.transform.lossyScale.x * 0.5f;

                Bfg10kFadeSheath(bfg10kOrbPulseMat,
                        bfg10kOrbPulse.transform.position,
                        bfg10kOrbPulse.transform.position,
                        shellRadius, 0.15f * (1f - phase));
            }
        }

        // The ground pool spreads and brightens with the charge -
        // small and faint at the start, a wide breathing sheet of
        // green under the cannon by the last seconds. Width in
        // WORLD metres (the disc is not parented to the gun); the
        // fade's width is the eye distance at which it starts to
        // dim, so standing on it washes out underfoot while the view
        // from the side stays full.
        if (bfg10kDisc != null)
        {
            float poolRadius = Mathf.Lerp(2f, Bfg10kHalfLen * 0.65f, k * k);

            bfg10kDisc.transform.localScale =
                    new Vector3(poolRadius * 2f, 0.06f, poolRadius * 2f);

            if (bfg10kDiscMat != null)
            {
                float breath = 0.85f + 0.15f * Mathf.Sin(Time.time * 3.4f);

                // Boiling under the cannon, not a painted circle.
                Bfg10kBoil(bfg10kDiscMat, Bfg10kGlowFrames());

                Bfg10kFadeSheath(bfg10kDiscMat,
                        bfg10kDisc.transform.position, bfg10kDisc.transform.position,
                        1.5f * Bfg10kScale,
                        Mathf.Lerp(0.14f, 0.52f, k) * breath);
            }
        }

        // The feed line's far end races toward the muzzle - a slow
        // crawl at first, a hard surge in the last seconds - with a
        // width that crackles and an alpha that climbs with the
        // charge, so the last moments show power visibly POURING
        // into the barrel.
        if (bfg10kFeed != null)
        {
            float reach = Mathf.Lerp(0.12f, 1f, k * k);
            float endZ  = Mathf.Lerp(bfg10kFeedStart, bfg10kFeedMouth.z, reach);
            float len   = endZ - bfg10kFeedStart;

            float width = 0.7f + 0.2f * Mathf.PerlinNoise(Time.time * 18f, 4.4f);

            bfg10kFeed.transform.localPosition = new Vector3(
                    bfg10kFeedTop.x, bfg10kFeedTop.y,
                    (bfg10kFeedStart + endZ) * 0.5f);
            Bfg10kSizeGlow(bfg10kFeed.transform, width, len);

            if (bfg10kFeedMat != null)
            {
                // Eye measured along the line itself: stand under
                // the spine and it dims, watch it from across the
                // room and it burns. The boil races the current
                // toward the muzzle while it climbs.
                Transform ft  = bfg10kFeed.transform;
                Vector3   mid = ft.position;
                Vector3   dir = ft.forward;

                Bfg10kBoil(bfg10kFeedMat, Bfg10kStripFrames());
                Bfg10kScroll(bfg10kFeedMat, 2.6f);

                Bfg10kFadeSheath(bfg10kFeedMat,
                        mid - dir * len * 0.5f * Bfg10kScale,
                        mid + dir * len * 0.5f * Bfg10kScale,
                        width * Bfg10kScale,
                        Mathf.Lerp(0.25f, 0.75f, k));
            }
        }
    }

    // The red lock plate: "SYSTEM LOCK ENGAGED" bracketed in red,
    // hanging just below the eye line for the whole charge - the
    // reference footage's HUD locking onto the target before the
    // shot. Built as a plain local TMP (never a Console asset: the
    // room never hears it, only the shooter sees it), and rebuilt by
    // the tick if anything takes it down mid-charge.
    private static void Bfg10kLockHudShow()
    {
        if (bfg10kLockHud != null)
            return;

        VRRig rig = VRRig.LocalRig;

        if (rig == null || rig.headMesh == null)
            return;

        GameObject hud = new("RIFTIX_Bfg10kLockHud");
        TextMeshPro mesh = hud.AddComponent<TextMeshPro>();

        mesh.text                   = "<< SYSTEM LOCK ENGAGED >>";
        mesh.alignment              = TextAlignmentOptions.Center;
        mesh.rectTransform.sizeDelta = new Vector2(0.75f, 0.12f);
        mesh.enableAutoSizing       = true;
        mesh.fontSize               = 0.06f;
        mesh.fontSizeMin            = 0.02f;
        mesh.fontSizeMax            = 0.3f;
        mesh.textWrappingMode       = TextWrappingModes.NoWrap;
        mesh.outlineColor           = Color.black;
        mesh.outlineWidth           = 0.35f;
        mesh.color                  = new Color(1f, 0.16f, 0.16f, 0f);

        // The nametag font - it may be a frame or two late, so the
        // tick keeps filling it in until it lands.
        if (rig.playerText1 != null)
            mesh.font = rig.playerText1.font;

        bfg10kLockHud  = hud;
        bfg10kLockText = mesh;
    }

    // Every frame of the charge: keep the plate parented to the
    // VIEW - the head target (the HMD's own transform, exactly
    // where you look) with the camera as the desktop fallback - a
    // fixed local offset a little under arm's length out and a
    // finger below the eye line. The first cut world-positioned it
    // every frame off a forward that did not match what the window
    // shows, and it parked in the bottom-left corner of every
    // screenshot; a local offset on the right parent is correct by
    // construction and cannot drift. Then pulse it - slow and
    // steady early, faster and harder as the clock runs out, so the
    // last moments read as "about to go" in step with the orb's
    // own flicker.
    private static void Bfg10kLockHudTick(float t)
    {
        Bfg10kLockHudShow();

        if (bfg10kLockHud == null || bfg10kLockText == null)
            return;

        VRRig rig = VRRig.LocalRig;
        Camera cam = Camera.main;

        Transform parent = null;

        if (rig != null && rig.head != null && rig.headMesh != null)
        {
            parent = rig.head.rigTarget != null
                    ? rig.head.rigTarget.transform
                    : rig.headMesh.transform;
        }
        else if (cam != null)
        {
            parent = cam.transform;
        }

        if (parent == null)
            return;

        Transform plate = bfg10kLockHud.transform;

        if (plate.parent != parent)
        {
            plate.SetParent(parent, false);
            plate.localPosition = new Vector3(0f, -0.12f, 0.8f);
            plate.localRotation = Quaternion.identity;
        }

        // The rig is scaled to the player's height: cancel the
        // parent's scale so the plate keeps its world size, then
        // let it swell slightly with the clock.
        Vector3 ps = parent.lossyScale;

        Vector3 inv = new Vector3(
                Mathf.Abs(ps.x) < 0.0001f ? 1f : 1f / ps.x,
                Mathf.Abs(ps.y) < 0.0001f ? 1f : 1f / ps.y,
                Mathf.Abs(ps.z) < 0.0001f ? 1f : 1f / ps.z);

        plate.localScale = inv * Mathf.Lerp(0.92f, 1.12f, t);

        // The font lands late (as it does for the nametags) - the
        // moment it exists, push ZTest to Always through an INSTANCED
        // material so a wall you lean into can never swallow the
        // plate, and so this never touches the shared font material.
        if (!bfg10kLockZTest && bfg10kLockText.font != null)
        {
            bfg10kLockZTest = true;

            try
            {
                bfg10kLockMat = bfg10kLockText.fontMaterial;

                if (bfg10kLockMat != null)
                    bfg10kLockMat.SetInt("_ZTest",
                            (int)UnityEngine.Rendering.CompareFunction.Always);
            }
            catch { }
        }

        // Alpha: in over the first half second of the charge, then a
        // heartbeat whose dips sharpen as t runs to one.
        float fade  = Mathf.Clamp01(t / 0.5f);
        float beat  = 0.5f + 0.5f * Mathf.Sin(Time.time * Mathf.Lerp(6f, 16f, t));
        float alpha = fade * Mathf.Lerp(0.55f, 1f, beat * beat);

        bfg10kLockText.color = new Color(1f, 0.16f, 0.16f, alpha);
    }

    // Every frame of the charge: the emissive parts climb from
    // their baked glow toward a full blaze, flickering harder as
    // the clock runs out - always GREEN, like the reference
    // footage's strip - then the arcs crackle over them. Nothing to
    // restore here - the base colours live in bfg10kGlowE and the
    // restore is Drop's job.
    private static void Bfg10kChargePanels(float t)
    {
        if (bfg10kGlowM == null && !Bfg10kCaptureGlow(true))
            return;

        // Stays GREEN the whole way: the reference footage's strip
        // is saturated green even at full burn - the only white in
        // the charge comes from the ARCS, never from the panel.
        // The boost is deliberately capped: the first cut ran to
        // nine-times plus a white tint and the panel's bright
        // albedo blew straight past it, so the game showed a WHITE
        // panel with green symbols instead of a blazing green one.
        float boost = Mathf.Lerp(1f, 3.5f, t * t);
        float noise = Mathf.PerlinNoise(Time.time * 26f, 5.1f);
        float flick = 1f + t * (noise - 0.5f) * 0.9f;

        // What climbs: the true colour where the pack already glows,
        // the synthetic green on the barrel's black-emission parts.
        Color[] bases = bfg10kGlowC ?? bfg10kGlowE;

        for (int i = 0; i < bfg10kGlowM.Length; i++)
        {
            Material m = bfg10kGlowM[i];

            if (m == null)
                continue;

            if (!bfg10kGlowK[i])
                m.EnableKeyword("_EMISSION");

            m.SetColor("_EmissionColor", bases[i] * (boost * flick));

            // The barrel's albedo drops with the clock: those
            // panels are white, and in daylight their surface sits
            // near 0.8 on every channel - green emission on top of
            // that floor clips to pale mint (the screenshot's
            // slab). Scaled to a fifteenth within the first
            // two seconds, the same emission lands on a dark
            // surface and reads as deep saturated green. The
            // restore puts the original albedo straight back.
            if (bfg10kGlowB != null && bfg10kGlowB[i] && bfg10kGlowA != null)
            {
                Color dark = bfg10kGlowA[i] *
                        Mathf.Lerp(1f, 0.15f, Mathf.Clamp01(t * 6f));

                if (m.HasProperty("_BaseColor"))
                    m.SetColor("_BaseColor", dark);
                else if (m.HasProperty("_Color"))
                    m.SetColor("_Color", dark);
            }
        }

        Bfg10kArcTick(t);
    }

    // One capture per charge: the emissive materials with their
    // base colours and keyword state, the glow hosts for the arcs,
    // and the arcs themselves. Returns false only when there is no
    // live gun to read - the caller retries next frame.
    private static bool Bfg10kCaptureGlow(bool withArcs)
    {
        if (!Alive(bfg10kAssetId))
            return false;

        Renderer[] rends = GTConsole.ConsoleAssets[bfg10kAssetId].AssetObject
                .GetComponentsInChildren<Renderer>(true);

        List<Material> mats = new();
        List<Color>    cols = new();
        List<Color>    als  = new();
        List<bool>     bars = new();
        List<bool>     keys = new();
        List<Renderer> hosts = new();

        foreach (Renderer r in rends)
        {
            bool emissive = false;

            // The barrel: the loader slot (the dark panel the
            // reference footage's strip runs through) and the two
            // side panels around it. The pack ships all three with
            // BLACK emission - each has its own material, so
            // lighting them by name lights no other part - yet this
            // is exactly the slot that has to blaze. They are
            // captured too, with a synthetic green charge base; the
            // true original (black) still goes into cols, so the
            // restore puts back precisely what shipped.
            bool barrel = r.name.Contains("Loader") || r.name.Contains("Side_Body");

            foreach (Material m in r.sharedMaterials)
            {
                if (m == null || !m.HasProperty("_EmissionColor"))
                    continue;

                Color e = m.GetColor("_EmissionColor");

                // Only the parts that already glow - plus the
                // barrel, by name. The rest of the dark body's
                // black emission stays black however hard it is
                // multiplied.
                if (e.maxColorComponent < 0.02f && !barrel)
                    continue;

                if (mats.Contains(m))
                {
                    emissive = true;
                    continue;
                }

                mats.Add(m);
                cols.Add(e);
                als.Add(m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor")
                        : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white);
                bars.Add(barrel);
                keys.Add(m.IsKeywordEnabled("_EMISSION"));
                emissive = true;
            }

            if (emissive)
                hosts.Add(r);
        }

        // Nothing on this pack glows through emission - it bakes
        // the glow into plain colour. The boost has nothing to
        // boost, but the arcs still have the whole gun to crackle
        // over, so the charge still reads as charging.
        if (hosts.Count == 0)
            hosts.AddRange(rends);

        bfg10kGlowM = mats.ToArray();
        bfg10kGlowE = cols.ToArray();
        bfg10kGlowA = als.ToArray();
        bfg10kGlowB = bars.ToArray();
        bfg10kGlowK = keys.ToArray();
        bfg10kGlowR = hosts.Count > 0 ? hosts.ToArray() : null;

        // What the ramp MULTIPLIES: the true colour for everything
        // that already glowed, a saturated green for the barrel's
        // black-emission parts - zero times any boost is still
        // zero, so those need a base to climb from. Red and blue
        // sit at essentially nothing on purpose: the first cut
        // shipped (0.10, 0.95, 0.30), and those channels rode the
        // boost straight past the white point - with the panels'
        // white daylight albedo under them the whole barrel
        // clipped to pale mint. Near-zero R/B keeps the hue green
        // however hard it burns.
        bfg10kGlowC = new Color[cols.Count];

        for (int i = 0; i < cols.Count; i++)
            bfg10kGlowC[i] = bars[i] ? new Color(0.01f, 0.65f, 0.04f) : cols[i];

        if (withArcs)
            Bfg10kMakeArcs();

        return true;
    }

    // Three slivers over the glowing parts, born once per charge
    // and parked inactive - ArcTick wakes them a few frames at a
    // time. Materials are ours (created here), so Drop destroys
    // them alongside the arcs.
    private static void Bfg10kMakeArcs()
    {
        if (bfg10kArcs != null || bfg10kGlowR == null || bfg10kGlowR.Length == 0 ||
            !Alive(bfg10kAssetId))
            return;

        Transform gun = GTConsole.ConsoleAssets[bfg10kAssetId].AssetObject.transform;

        bfg10kArcs     = new GameObject[3];
        bfg10kArcMat   = new Material[3];
        bfg10kArcUntil = new float[3];

        for (int i = 0; i < bfg10kArcs.Length; i++)
        {
            GameObject arc = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(arc.GetComponent<Collider>());
            arc.name = "RIFTIX_Bfg10kArc";
            arc.transform.SetParent(gun, false);

            Renderer r     = arc.GetComponent<Renderer>();
            Material mat   = null;

            if (r != null)
            {
                mat = FinaleTransparentMaterial(new Color(0.85f, 1f, 0.9f, 0.95f), true);

                if (mat != null)
                    SetFxMaterial(r, mat);
                else
                {
                    Object.Destroy(arc);
                    arc = null;
                }
            }
            else
            {
                Object.Destroy(arc);
                arc = null;
            }

            bfg10kArcs[i]     = arc;
            bfg10kArcMat[i]   = mat;
            bfg10kArcUntil[i] = Time.time + UnityEngine.Random.Range(0f, 0.35f);

            if (arc != null)
                arc.SetActive(false);
        }
    }

    // The crackle: each arc lives for a few frames over a random
    // spot of a glowing host, then goes dark - coming back sooner
    // and sooner as t runs to one, the way a charge builds its
    // arcs just before it lets go.
    private static void Bfg10kArcTick(float t)
    {
        if (bfg10kArcs == null || bfg10kGlowR == null)
            return;

        for (int i = 0; i < bfg10kArcs.Length; i++)
        {
            GameObject arc = bfg10kArcs[i];

            if (arc == null || Time.time < bfg10kArcUntil[i])
                continue;

            arc.SetActive(false);

            // Sometimes a beat of dark between sparks - more often
            // a beat early than late.
            if (UnityEngine.Random.Range(0f, 1f) > 0.3f + 0.6f * t)
            {
                bfg10kArcUntil[i] = Time.time + Mathf.Lerp(0.5f, 0.12f, t);
                continue;
            }

            Renderer host = bfg10kGlowR[
                    UnityEngine.Random.Range(0, bfg10kGlowR.Length)];

            if (host == null || host.transform == null)
            {
                bfg10kArcUntil[i] = Time.time + 0.2f;
                continue;
            }

            // Sizing off the host's MESH bounds, in the host's own
            // space with the arc re-parented onto it: the first cut
            // used the world bounds' diagonal (metres long on this
            // seventy metre gun) at a fully random orientation, and
            // the game showed a pale plank lying across the barrel.
            // Now the sliver lies ALONG the mesh's longest axis,
            // inside its extents, thin as a wire - current running
            // under the panel glass, not a stripe painted on it.
            MeshFilter filter = host.GetComponent<MeshFilter>();

            Vector3 centre;
            Vector3 ext;

            if (filter != null && filter.sharedMesh != null)
            {
                centre = filter.sharedMesh.bounds.center;
                ext    = filter.sharedMesh.bounds.extents;
            }
            else
            {
                // Last resort (a skinned host): world AABB roughly
                // converted back into the host's local space.
                Bounds  wb = host.bounds;
                Vector3 wv = host.transform.InverseTransformVector(wb.extents);

                centre = host.transform.InverseTransformPoint(wb.center);
                ext    = new Vector3(Mathf.Abs(wv.x), Mathf.Abs(wv.y), Mathf.Abs(wv.z));
            }

            float longest = Mathf.Max(ext.x, Mathf.Max(ext.y, ext.z));

            if (longest < 0.001f)
            {
                bfg10kArcUntil[i] = Time.time + 0.2f;
                continue;
            }

            float len = longest * UnityEngine.Random.Range(0.5f, 0.85f);
            Vector3 thick = new Vector3(
                    Mathf.Max(0.01f, ext.x * 0.5f),
                    Mathf.Max(0.01f, ext.y * 0.5f),
                    Mathf.Max(0.01f, ext.z * 0.5f));
            Vector3 scale;

            if (ext.x >= ext.y && ext.x >= ext.z)
                scale = new Vector3(len, thick.y, thick.z);
            else if (ext.y >= ext.x && ext.y >= ext.z)
                scale = new Vector3(thick.x, len, thick.z);
            else
                scale = new Vector3(thick.x, thick.y, len);

            Vector3 spot = centre + new Vector3(
                    UnityEngine.Random.Range(-0.55f, 0.55f) * ext.x,
                    UnityEngine.Random.Range(-0.55f, 0.55f) * ext.y,
                    UnityEngine.Random.Range(-0.55f, 0.55f) * ext.z);

            arc.transform.SetParent(host.transform, false);
            arc.transform.localPosition = spot;
            arc.transform.localRotation =
                    Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(-14f, 14f));
            arc.transform.localScale = scale;

            arc.SetActive(true);
            bfg10kArcUntil[i] = Time.time +
                    UnityEngine.Random.Range(0.04f, 0.09f);
        }
    }

    // Back to exactly what the pack shipped: base emission colour,
    // original keyword state, arcs and their materials destroyed.
    // Called from Drop (cancel, fire, despawn, admin gone) and from
    // the flash's own decay - every path out of a glowing gun.
    private static void Bfg10kRestoreGlow()
    {
        if (bfg10kGlowM != null)
        {
            for (int i = 0; i < bfg10kGlowM.Length; i++)
            {
                Material m = bfg10kGlowM[i];

                if (m == null)
                    continue;

                m.SetColor("_EmissionColor", bfg10kGlowE[i]);

                // The darkened barrel panels go back to their
                // original albedo - every way out of a glowing
                // gun lands here, so nothing stays dimmed.
                if (bfg10kGlowB != null && bfg10kGlowB[i] &&
                    bfg10kGlowA != null && i < bfg10kGlowA.Length)
                {
                    if (m.HasProperty("_BaseColor"))
                        m.SetColor("_BaseColor", bfg10kGlowA[i]);
                    else if (m.HasProperty("_Color"))
                        m.SetColor("_Color", bfg10kGlowA[i]);
                }

                if (bfg10kGlowK != null && !bfg10kGlowK[i])
                    m.DisableKeyword("_EMISSION");
            }
        }

        bfg10kGlowM = null;
        bfg10kGlowE = null;
        bfg10kGlowC = null;
        bfg10kGlowA = null;
        bfg10kGlowB = null;
        bfg10kGlowK = null;
        bfg10kGlowR = null;

        if (bfg10kArcs != null)
        {
            foreach (GameObject arc in bfg10kArcs)
            {
                if (arc != null)
                    Object.Destroy(arc);
            }
        }

        if (bfg10kArcMat != null)
        {
            foreach (Material mat in bfg10kArcMat)
            {
                if (mat != null)
                    Object.Destroy(mat);
            }
        }

        bfg10kArcs     = null;
        bfg10kArcMat   = null;
        bfg10kArcUntil = null;
    }

    // The fire's pop: Drop has already put the glow back to baked,
    // so re-capture (no arcs this time - they died with the charge)
    // and let FlashTick burn the panels white-green for a beat
    // before settling them. This is the reference footage's
    // side-panel flash the instant the shot leaves.
    private static void Bfg10kFlashGlow()
    {
        if (bfg10kGlowM == null && !Bfg10kCaptureGlow(false))
            return;

        bfg10kGlowFlash = Time.time;
    }

    // Runs from the tick every frame whether or not a charge is
    // live: the flash decays over nearly half a second, then the
    // glow is restored and this goes back to sleeping. With the gun
    // gone the materials read fake-null, the loop touches nothing,
    // and the restore just nulls the arrays.
    private static void Bfg10kFlashTick()
    {
        if (bfg10kGlowFlash < 0f || bfg10kGlowM == null)
            return;

        float age = Time.time - bfg10kGlowFlash;

        if (age >= 0.45f)
        {
            Bfg10kRestoreGlow();
            bfg10kGlowFlash = -10f;
            return;
        }

        float k     = 1f - age / 0.45f;
        float boost = 1f + 4f * k * k;
        float noise = Mathf.PerlinNoise(Time.time * 40f, 9.4f);

        for (int i = 0; i < bfg10kGlowM.Length; i++)
        {
            Material m = bfg10kGlowM[i];

            if (m == null)
                continue;

            if (!bfg10kGlowK[i])
                m.EnableKeyword("_EMISSION");

            Color c   = bfg10kGlowE[i] * (boost * (0.85f + 0.3f * noise));
            Color hot = new Color(0.85f, 1f, 0.9f) * (boost * 0.8f);

            m.SetColor("_EmissionColor", Color.Lerp(c, hot, k));
        }
    }

    // Charge gone without firing (gun removed, admin right lost, room
    // change): the orb usually dies as a child of the gun, but the
    // STATE has to come down here too or the next A press thinks a
    // charge is already running.
    private static void DropBfg10kCharge()
    {
        if (bfg10kOrb != null)
            Object.Destroy(bfg10kOrb);

        // The sparks ride the muzzle (see StartCharge), so they do
        // NOT die with the orb - take them here. The ground pool is
        // world-parented and the feed rides the gun, so both are
        // taken here too.
        if (bfg10kOrbSparks != null)
            Object.Destroy(bfg10kOrbSparks.gameObject);

        if (bfg10kDisc != null)
            Object.Destroy(bfg10kDisc);

        if (bfg10kFeed != null)
            Object.Destroy(bfg10kFeed);

        bfg10kOrb         = null;
        bfg10kOrbLight    = null;
        bfg10kOrbPulse    = null;
        bfg10kOrbPulseMat = null;
        bfg10kOrbHalo     = null;
        bfg10kOrbHaloMat  = null;
        bfg10kOrbArcs     = null;
        bfg10kOrbArcMats  = null;
        bfg10kOrbSparks   = null;
        bfg10kOrbCoreMat  = null;
        bfg10kOrbBloom    = null;
        bfg10kOrbBloomMat = null;
        bfg10kOrbStar     = null;
        bfg10kOrbStarMat  = null;
        bfg10kDisc        = null;
        bfg10kDiscMat     = null;
        bfg10kFeed        = null;
        bfg10kFeedMat     = null;
        bfg10kFeedMouth   = default;
        bfg10kFeedTop     = default;
        bfg10kFeedStart   = 0f;

        // The lock plate is the charge's own HUD: it comes down with
        // the charge like the orb, the disc and the feed. The ZTest
        // material was INSTANCED off the font (never the font's own),
        // so it is destroyed here too rather than left detached.
        if (bfg10kLockHud != null)
            Object.Destroy(bfg10kLockHud);

        if (bfg10kLockMat != null)
            Object.Destroy(bfg10kLockMat);

        bfg10kLockHud   = null;
        bfg10kLockText  = null;
        bfg10kLockMat   = null;
        bfg10kLockZTest = false;

        // The panels go back to their baked glow and the arcs die
        // with the charge - every way out of a glowing gun lands
        // here (cancel, fire, despawn, admin gone).
        Bfg10kRestoreGlow();
        bfg10kGlowFlash = -10f;

        bfg10kCharging    = false;
        bfg10kChargeStart = 0f;
    }

    // Ten seconds up: it fires itself. Flash, blast, muzzle burst,
    // the hand buzzes - then the LONG green beam down the barrel
    // (which stops at the wall) plus one thick lock-on beam per
    // RIFTIX player. The riftix property is what "on your menu"
    // means on the network: a player without it is never locked, and
    // even a locked player is untouched - no damage, no shove, no
    // kill. The beams are the whole payload.
    private static void Bfg10kFire()
    {
        if (!Alive(bfg10kAssetId))
        {
            DropBfg10kCharge();
            return;
        }

        DropBfg10kCharge();

        // The panels pop white-green the instant the shot leaves -
        // the reference footage's side-panel flash - then decay to
        // the baked glow over the next half second.
        Bfg10kFlashGlow();

        Transform gun = GTConsole.ConsoleAssets[bfg10kAssetId].AssetObject.transform;

        Transform muzzleChild = gun.Find("Muzzle");
        Vector3 muzzle = muzzleChild != null
                                 ? muzzleChild.position
                                 : gun.TransformPoint(0f, 0f, Bfg10kMuzzleFallback);

        // Flash and burst scaled for the thirty metre muzzle - but
        // kept LOCAL to the mouth: the first cut (40 reach, 48
        // intensity) lit the whole map and the sky green and the
        // test came back as a solid green screen. This still burns
        // at the barrel; it just does not wash the room.
        // Scaled for the seventy metre mouth: the flash reaches as
        // far as the gun is long so the blast lights the ground in
        // front of it, and the burst sizes and travels
        // proportionally so it still reads from seventy metres back
        // instead of vanishing at that distance.
        SsgFlashAt(muzzle, 30f * Bfg10kScale, 30f, 0.2f, new Color(0.4f, 1f, 0.45f));

        BfgParticleCloud(muzzle, 44, new Color(0.55f, 1f, 0.5f, 0.9f),
                new ParticleSystem.MinMaxCurve(6f * Bfg10kScale, 16f * Bfg10kScale),
                new ParticleSystem.MinMaxCurve(0.24f * Bfg10kScale, 0.64f * Bfg10kScale),
                0.5f, 0.5f * Bfg10kScale, false);

        BfgBlastBurst(muzzle, Bfg10kScale);

        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, bfg10kAssetId, "Sound", null);

        // The MAIN shot: one long green beam down the barrel that
        // runs until it MEETS the world - the Critter map's wall, a
        // rock, whoever is standing in front - and stops there with
        // a burst on the impact. Gun children are skipped so it can
        // never end inside the barrel it just left; everything else
        // counts, and with nothing in the way it runs out to maximum
        // range. It follows the aim: the right stick turned the gun,
        // so this line goes where the barrel points.
        Vector3 shotDir = gun.forward;
        Vector3 shotEnd = muzzle + shotDir * Bfg10kShotRange;
        float   shotAt  = Bfg10kShotRange;
        bool    struck  = false;

        // Triggers do NOT stop it. The Critter map is threaded with
        // invisible trigger volumes - the TeleportNodes among them -
        // and the raycast used to end the beam on the first one it
        // met, which is why the shot came out as a stub instead of
        // the long line. Trigger colliders are excluded outright,
        // gun geometry is skipped, and anything within a couple of
        // metres of the mouth is the barrel's own volume, not a wall.
        foreach (RaycastHit wall in Physics.RaycastAll(muzzle, shotDir, Bfg10kShotRange,
                         Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (wall.transform == gun || wall.transform.IsChildOf(gun))
                continue;

            if (wall.distance < Bfg10kMuzzleClear)
                continue;

            if (wall.distance < shotAt)
            {
                shotAt = wall.distance;
                shotEnd = wall.point;
                struck  = true;
            }
        }

        if (struck)
        {
            // Where it LANDS: green grit kicked off the surface, so
            // the beam visibly connects with the wall instead of
            // being painted over it.
            BfgParticleCloud(shotEnd, 26, new Color(0.55f, 1f, 0.5f, 0.9f),
                    new ParticleSystem.MinMaxCurve(4f * Bfg10kScale, 11f * Bfg10kScale),
                    new ParticleSystem.MinMaxCurve(0.20f * Bfg10kScale, 0.55f * Bfg10kScale),
                    0.5f, 0.5f * Bfg10kScale, false);
        }

        // One line per shot in the game log: where the beam went and
        // which eye the fades are measuring from. If the screen still
        // goes green this line says whether any beam even existed.
        Bfg10kEye(out Vector3 fireEye);

        UnityEngine.Debug.Log("[RIFTIX] BFG10k fire len=" + shotAt.ToString("F1") +
                " struck=" + struck + " muzzle=" + muzzle.ToString("F1") +
                " end=" + shotEnd.ToString("F1") + " eye=" + fireEye.ToString("F1"));

        CoroutineManager.Instance.StartCoroutine(
                Bfg10kShot(muzzle, shotEnd, struck, bfg10kAssetId));

        GorillaTagger tagger = GorillaTagger.Instance;

        if (tagger != null)
            tagger.StartVibration(false, 1f, 0.22f);

        int locks = 0;

        foreach (VRRig rig in VRRigCache.ActiveRigs)
        {
            if (rig == null || rig == VRRig.LocalRig || rig.Creator == null)
                continue;

            Photon.Realtime.Player player = rig.Creator.GetPlayerRef();

            if (player == null || player.CustomProperties == null ||
                !player.CustomProperties.ContainsKey("riftix"))
                continue;

            Transform target = rig.headMesh != null
                                       ? rig.headMesh.transform
                                       : rig.transform;

            CoroutineManager.Instance.StartCoroutine(Bfg10kBeam(muzzle, target, bfg10kAssetId));
            locks++;
        }

        NotifiLib.SendNotification(locks > 0
                                           ? $"BFG 10000 fired - long green beam slammed into the wall, lock-on beams on {locks} RIFTIX player{(locks == 1 ? "" : "s")}."
                                           : "BFG 10000 fired - long green beam ran to the wall; no RIFTIX players in the room to lock onto.");
    }

    // One lock-on beam: a green sheath with a white-hot core that
    // STICKS to the target - re-aimed every frame for as long as it
    // burns, so a player who ducks drags the line with them - then it
    // dies on its own clock, or the gun's, or theirs. It touches
    // nothing: no damage, no shove, no kill. Local like every other FX
    // on this page.
    private static IEnumerator Bfg10kBeam(Vector3 from, Transform target, int gunId)
    {
        GameObject beam = new("RIFTIX_Bfg10kBeam");

        // Two crossed quads on the soft strip texture, not a cube:
        // the old stretched cube had hard box edges from every angle.
        GameObject glow = new("glow");
        glow.transform.SetParent(beam.transform, false);

        // Low alpha on purpose: at 0.5 a beam crossing the view
        // washed the sky green. The fade below finishes the job
        // up close.
        Material sheathMat = FinaleTransparentMaterial(new Color(0.15f, 1f, 0.3f, 0.42f), true);

        if (sheathMat != null)
        {
            sheathMat.mainTexture = Bfg10kStripFrames()[0];
            Bfg10kMakeGlow(glow, sheathMat, Bfg10kBeamGlow, Bfg10kBeamGlow);
        }
        else
        {
            Object.Destroy(glow);
            glow = null;
        }

        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(core.GetComponent<Collider>());
        core.transform.SetParent(beam.transform, false);

        Renderer coreRenderer = core.GetComponent<Renderer>();
        Material  coreMat     = null;

        if (coreRenderer != null)
        {
            Material material = FinaleOpaqueMaterial(new Color(1f, 1f, 0.96f));

            if (material != null)
            {
                // Rolling plasma frames on the white line: the core
                // BOILS like the rest of the energy instead of
                // standing there as a smooth plastic rod.
                material.mainTexture = Bfg10kPlasmaFrames()[0];
                SetFxMaterial(coreRenderer, material);

                coreMat = material;
            }
        }

        // TWO layers of moving energy: the wide glow, then this
        // hot inner line boiling a quarter-phase behind it. One
        // flat gradient reads as a decal; two counter-phased
        // layers read as depth.
        GameObject glowIn = new("glowIn");
        glowIn.transform.SetParent(beam.transform, false);

        Material innerMat = FinaleTransparentMaterial(new Color(0.8f, 1f, 0.78f, 0.5f), true);

        if (innerMat != null)
        {
            innerMat.mainTexture = Bfg10kStripFrames()[0];
            Bfg10kMakeGlow(glowIn, innerMat,
                    Bfg10kBeamGlow * 0.6f, Bfg10kBeamGlow * 0.6f);
        }
        else
        {
            Object.Destroy(glowIn);
            glowIn = null;
        }

        // The white line WRITHES: short hot segments whose lateral
        // offsets snap into a fresh arrangement nine times a
        // second, so the core crawls like live arc instead of
        // standing there as one perfectly straight bar.
        GameObject[] knots   = new GameObject[5];
        Material[]   knotMat = new Material[5];

        for (int i = 0; i < knots.Length; i++)
        {
            // Soft glow billboard, not a cube: solid white boxes
            // riding the rod were the most artificial thing on the
            // beam. A radial glow reads as a bulge of light.
            GameObject knot = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(knot.GetComponent<Collider>());
            knot.name = "RIFTIX_Bfg10kKnot";
            knot.transform.SetParent(beam.transform, false);

            Renderer knotRenderer = knot.GetComponent<Renderer>();

            knotMat[i] = knotRenderer != null
                    ? FinaleTransparentMaterial(new Color(0.92f, 1f, 0.94f, 0.8f), true) : null;

            if (knotMat[i] != null)
            {
                knotMat[i].mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(knotRenderer, knotMat[i]);
            }
            else
            {
                Object.Destroy(knot);
                knot = null;
            }

            knots[i] = knot;
        }

        // The current IN the line: a bright knot of energy running
        // the beam from mouth to target over and over, so it reads
        // as power flowing rather than a painted bar. A child of the
        // beam, so it dies with it.
        GameObject surge = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(surge.GetComponent<Collider>());
        surge.transform.SetParent(beam.transform, false);

        Renderer surgeRenderer = surge.GetComponent<Renderer>();

        if (surgeRenderer != null)
        {
            Material material = FinaleTransparentMaterial(new Color(1f, 1f, 0.95f, 0.85f), true);

            if (material != null)
            {
                material.mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(surgeRenderer, material);
            }
            else
                Object.Destroy(surge);
        }

        TrackBfg10kFx(beam);

        float born = Time.time;

        while (Time.time - born < Bfg10kBeamLife &&
               beam != null && target != null && Alive(gunId))
        {
            Vector3 span   = target.position - from;
            float   length = span.magnitude;

            if (length > 0.05f)
            {
                // ONE steady line - same reasoning as the shot: the
                // 30 Hz width jitter that ran here chopped the
                // lock-on into dashes. Slow ORGANIC breath only -
                // Perlin, so the width wanders instead of ticking.
                float crackle = 1f + 0.10f *
                        (Mathf.PerlinNoise(Time.time * 4.5f, 11.3f) - 0.5f);

                // Fast brightness flicker over the width breath -
                // light never holds steady, and a beam that does
                // reads as a texture pasted on the scene.
                float flick = 0.82f + 0.18f *
                        Mathf.PerlinNoise(Time.time * 16f, 3.3f);

                // The eye, resolved ONCE per frame for every
                // billboard below - Camera.main is not free and the
                // knots, the surge and the flecks all need it.
                bool hasEye = Bfg10kEye(out Vector3 fxEye);

                // The boil: noise racing down the line frame by
                // frame - the energy never sits still.
                Bfg10kBoil(sheathMat, Bfg10kStripFrames());
                Bfg10kScroll(sheathMat, 0.7f);

                beam.transform.position = from + span * 0.5f;
                beam.transform.rotation = Quaternion.LookRotation(span / length);

                if (glow != null)
                {
                    Bfg10kSizeGlow(glow.transform, Bfg10kBeamGlow * crackle, length);
                }

                // Never solid green from in here: the sheath fades
                // out as the eye approaches the line.
                Bfg10kFadeSheath(sheathMat, from, target.position,
                        Bfg10kBeamGlow * crackle, 0.55f * flick);

                // The hot inner line rides inside the wide glow -
                // narrower, brighter, boiling a quarter-phase
                // behind the outer layer.
                if (glowIn != null)
                {
                    Bfg10kSizeGlow(glowIn.transform,
                            Bfg10kBeamGlow * 0.6f * crackle, length);
                }

                if (innerMat != null)
                {
                    Bfg10kBoil(innerMat, Bfg10kStripFrames(), 2);
                    Bfg10kScroll(innerMat, 1.7f);
                    Bfg10kFadeSheath(innerMat, from, target.position,
                            Bfg10kBeamGlow * 0.6f * crackle, 0.68f * flick);
                }

                // The core writhes: fresh offsets every ninth of a
                // second - arcs SNAP, they do not glide.
                if (knots != null)
                {
                    float snap = Mathf.Floor(Time.time * 9f);

                    for (int i = 0; i < knots.Length; i++)
                    {
                        if (knots[i] == null)
                            continue;

                        float ox = Mathf.PerlinNoise(snap * 1.7f, i * 13.1f) - 0.5f;
                        float oy = Mathf.PerlinNoise(snap * 1.7f + 50f, i * 13.1f) - 0.5f;
                        float side = Bfg10kBeamGlow * crackle * 0.16f;

                        knots[i].transform.localPosition = new Vector3(
                                ox * side, oy * side,
                                length * ((i + 0.5f) / knots.Length));
                        knots[i].transform.localScale =
                                Vector3.one * (Bfg10kBeamCore * 1.7f);

                        if (hasEye)
                        {
                            Vector3 toEye = fxEye - knots[i].transform.position;

                            if (toEye.sqrMagnitude > 0.0001f)
                                knots[i].transform.rotation =
                                        Quaternion.LookRotation(toEye.normalized);
                        }

                        if (knotMat != null && knotMat[i] != null)
                        {
                            Bfg10kFadeSheath(knotMat[i], from, target.position,
                                    Bfg10kBeamGlow * 0.5f,
                                    0.62f + 0.3f * Mathf.PerlinNoise(snap * 3.1f, i * 5.9f));
                        }
                    }
                }

                if (surge != null)
                {
                    // One knot a half second: mouth to target, then
                    // back to the mouth for the next one.
                    float run = Mathf.Repeat((Time.time - born) * 2f, 1f);

                    surge.transform.localPosition = Vector3.forward * (length * (run - 0.5f));
                    surge.transform.localScale =
                            Vector3.one * (Bfg10kBeamCore * 2.4f);

                    if (hasEye)
                    {
                        Vector3 toEye = fxEye - surge.transform.position;

                        if (toEye.sqrMagnitude > 0.0001f)
                            surge.transform.rotation =
                                    Quaternion.LookRotation(toEye.normalized);
                    }
                }

                if (core != null)
                {
                    core.transform.localScale =
                            new Vector3(Bfg10kBeamCore * crackle, Bfg10kBeamCore * crackle, length);
                }

                if (coreMat != null)
                    Bfg10kBoil(coreMat, Bfg10kPlasmaFrames());
            }

            yield return null;
        }

        bfg10kBeams.Remove(beam);

        if (beam != null)
            Object.Destroy(beam);
    }

    // The MAIN beam: a fixed line from the mouth to whatever the
    // raycast met (or out to maximum range when the way is clear).
    // It does not track anything - the wall does not move - so the
    // whole life is the crackle: sheath and white-hot core pulsing
    // on the same Perlin as the locks, and, when it struck, a green
    // pool of light burning on the impact point so the hit reads on
    // the wall itself. Two and a half seconds, then it dies; if the
    // gun goes first it dies with it. Touches nothing: no damage,
    // no shove, no kill - local FX like every beam on this page.
    private static IEnumerator Bfg10kShot(Vector3 from, Vector3 to, bool struck, int gunId)
    {
        GameObject beam = new("RIFTIX_Bfg10kShot");

        // Two crossed quads on the soft strip texture, not a cube:
        // the old stretched cube had hard box edges from every angle.
        GameObject glow = new("glow");
        glow.transform.SetParent(beam.transform, false);

        // Low alpha on purpose: at 0.5 a beam crossing the view
        // washed the sky green. The fade below finishes the job
        // up close.
        Material sheathMat = FinaleTransparentMaterial(new Color(0.12f, 1f, 0.25f, 0.35f), true);

        if (sheathMat != null)
        {
            sheathMat.mainTexture = Bfg10kStripFrames()[0];
            Bfg10kMakeGlow(glow, sheathMat, Bfg10kShotGlow, Bfg10kShotGlow);
        }
        else
        {
            Object.Destroy(glow);
            glow = null;
        }

        GameObject core = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Object.Destroy(core.GetComponent<Collider>());
        core.transform.SetParent(beam.transform, false);

        Renderer coreRenderer = core.GetComponent<Renderer>();
        Material  coreMat     = null;

        if (coreRenderer != null)
        {
            Material material = FinaleOpaqueMaterial(new Color(1f, 1f, 0.96f));

            if (material != null)
            {
                // Rolling plasma frames on the white line: the core
                // BOILS like the rest of the energy instead of
                // standing there as a smooth plastic rod.
                material.mainTexture = Bfg10kPlasmaFrames()[0];
                SetFxMaterial(coreRenderer, material);

                coreMat = material;
            }
        }

        // TWO layers of moving energy: the wide glow, then this
        // hot inner line boiling a quarter-phase behind it. One
        // flat gradient reads as a decal; two counter-phased
        // layers read as depth.
        GameObject glowIn = new("glowIn");
        glowIn.transform.SetParent(beam.transform, false);

        Material innerMat = FinaleTransparentMaterial(new Color(0.8f, 1f, 0.78f, 0.5f), true);

        if (innerMat != null)
        {
            innerMat.mainTexture = Bfg10kStripFrames()[0];
            Bfg10kMakeGlow(glowIn, innerMat,
                    Bfg10kShotGlow * 0.6f, Bfg10kShotGlow * 0.6f);
        }
        else
        {
            Object.Destroy(glowIn);
            glowIn = null;
        }

        // The white line WRITHES: short hot segments whose lateral
        // offsets snap into a fresh arrangement nine times a
        // second, so the core crawls like live arc instead of
        // standing there as one perfectly straight bar.
        GameObject[] knots   = new GameObject[7];
        Material[]   knotMat = new Material[7];

        for (int i = 0; i < knots.Length; i++)
        {
            // Soft glow billboard, not a cube: solid white boxes
            // riding the rod were the most artificial thing on the
            // beam. A radial glow reads as a bulge of light.
            GameObject knot = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(knot.GetComponent<Collider>());
            knot.name = "RIFTIX_Bfg10kKnot";
            knot.transform.SetParent(beam.transform, false);

            Renderer knotRenderer = knot.GetComponent<Renderer>();

            knotMat[i] = knotRenderer != null
                    ? FinaleTransparentMaterial(new Color(0.92f, 1f, 0.94f, 0.8f), true) : null;

            if (knotMat[i] != null)
            {
                knotMat[i].mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(knotRenderer, knotMat[i]);
            }
            else
            {
                Object.Destroy(knot);
                knot = null;
            }

            knots[i] = knot;
        }

        // The impact pool: only born when the beam actually met
        // something - a light hanging in the sky would light nothing.
        // Kept small on purpose - range twelve, intensity six: the
        // first cut (thirty / thirty-four) painted the entire map
        // green from wall to sky. This pools the light ON THE WALL it
        // struck and flickers gently, nothing more.
        Light pool = null;

        if (struck)
        {
            GameObject poolGo = new("RIFTIX_Bfg10kImpact");
            poolGo.transform.position = to;

            pool       = poolGo.AddComponent<Light>();
            pool.type       = LightType.Point;
            pool.color      = new Color(0.55f, 1f, 0.6f);
            pool.range      = 12f * Bfg10kScale;
            pool.intensity  = 6f * Bfg10kScale;
            pool.shadows    = LightShadows.None;
        }

        // The beam lights the world it crosses: a point light riding
        // the middle of the line, flickering on the same crackle
        // rhythm, so terrain under a long shot actually glows instead
        // of the beam being a sticker on the view. Child of the beam
        // - it moves with the line and dies with the shot.
        GameObject lightGo = new("RIFTIX_Bfg10kBeamLight");
        lightGo.transform.SetParent(beam.transform, false);

        Light beamLight = lightGo.AddComponent<Light>();
        beamLight.type      = LightType.Point;
        beamLight.color     = new Color(0.55f, 1f, 0.6f);
        beamLight.range     = 10f * Bfg10kScale;
        beamLight.intensity = 3f * Bfg10kScale;
        beamLight.shadows   = LightShadows.None;

        // The current IN the line: a bright knot of energy running
        // the beam from mouth to impact over and over, so it reads as
        // power flowing rather than a painted bar. A child of the
        // beam, so it dies with it.
        GameObject surge = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Object.Destroy(surge.GetComponent<Collider>());
        surge.transform.SetParent(beam.transform, false);

        Renderer surgeRenderer = surge.GetComponent<Renderer>();

        if (surgeRenderer != null)
        {
            Material material = FinaleTransparentMaterial(new Color(1f, 1f, 0.95f, 0.85f), true);

            if (material != null)
            {
                material.mainTexture = Bfg10kGlowTexture();
                SetFxMaterial(surgeRenderer, material);
            }
            else
                Object.Destroy(surge);
        }

        // The hit flaring where the beam meets the wall: a green
        // ball breathing on the impact point for as long as the beam
        // burns - only born when there IS an impact, and killed with
        // the gun through the FX list.
        GameObject flare     = null;
        Material  flareMat  = null;

        if (struck)
        {
            flare = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(flare.GetComponent<Collider>());
            flare.name = "RIFTIX_Bfg10kFlare";
            flare.transform.position = to;

            Renderer flareRenderer = flare.GetComponent<Renderer>();

            if (flareRenderer != null)
            {
                flareMat = FinaleTransparentMaterial(new Color(0.3f, 1f, 0.35f, 0.7f), true);

                if (flareMat != null)
                    SetFxMaterial(flareRenderer, flareMat);
                else
                {
                    Object.Destroy(flare);
                    flare = null;
                }
            }
        }

        // The blast front: a flat sheet blown out of the mouth the
        // instant it fires - the shockwave read. It swells hard and
        // coasts, thins as it goes and is gone inside a second, so
        // it reads as the blast LEAVING the barrel rather than an
        // object parked there. Flat against the shot direction, its
        // alpha run through the same camera fade as every other
        // surface here, and tracked so the orphan sweep owns it too.
        GameObject ring   = null;
        Material  ringMat = null;

        Vector3 front = to - from;

        if (front.sqrMagnitude < 0.0001f)
            front = Vector3.forward;

        ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Object.Destroy(ring.GetComponent<Collider>());
        ring.name = "RIFTIX_Bfg10kRing";
        ring.transform.position = from;
        ring.transform.rotation = Quaternion.FromToRotation(Vector3.up, front.normalized);

        Renderer ringRenderer = ring.GetComponent<Renderer>();

        if (ringRenderer != null)
        {
            ringMat = FinaleTransparentMaterial(new Color(0.3f, 1f, 0.35f, 0.5f), true);

            // The band texture turns the flat disc into an actual
            // wavefront: bright ring, transparent middle.
            if (ringMat != null)
            {
                ringMat.mainTexture = GetShockwaveTexture();
                SetFxMaterial(ringRenderer, ringMat);
            }
            else
            {
                Object.Destroy(ring);
                ring = null;
            }
        }
        else
        {
            Object.Destroy(ring);
            ring = null;
        }

        // The mouth FLASH: the instant the shot leaves, a white-hot
        // additive ball at the muzzle swells and dies inside a
        // quarter of a second - the punctuation that makes the
        // discharge read as an event instead of a line appearing.
        GameObject flash   = null;
        Material  flashMat = null;

        flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(flash.GetComponent<Collider>());
        flash.name = "RIFTIX_Bfg10kFlash";
        flash.transform.position = from;

        Renderer flashRenderer = flash.GetComponent<Renderer>();

        if (flashRenderer != null)
        {
            flashMat = FinaleTransparentMaterial(new Color(0.85f, 1f, 0.9f, 0.95f), true);

            if (flashMat != null)
                SetFxMaterial(flashRenderer, flashMat);
            else
            {
                Object.Destroy(flash);
                flash = null;
            }
        }

        // The wall SHOCK: a flat ring bursting OUT of the impact
        // point along the beam's own line - the hit visibly pushing
        // INTO the surface instead of being painted on it. Born only
        // on a real strike, gone inside three quarters of a second.
        // The echo rides the same gate: the wider ring that rolls
        // ACROSS the surface behind it, from the reference footage's
        // hit - green shockwave over the target, white sparks after.
        GameObject impact    = null;
        Material  impactMat  = null;
        GameObject echo      = null;
        Material  echoMat    = null;

        if (struck)
        {
            Vector3 outward = -front.normalized;

            // The white hail: billboards that self-destroy, thrown
            // from just IN FRONT of the surface so the burst spreads
            // outward instead of half of it burying itself in the
            // wall - plus the BFG's own physical sparks, tinted
            // white here instead of the blast's green.
            BfgParticleCloud(to + outward * 0.25f, 70,
                    new Color(1f, 1f, 1f, 0.95f),
                    new ParticleSystem.MinMaxCurve(8f, 19f),
                    new ParticleSystem.MinMaxCurve(0.04f, 0.13f),
                    0.6f, 0.8f, false);

            BfgSparks(to + outward * 0.3f,
                    new Color(1f, 1f, 1f), new Color(0.85f, 1f, 0.9f));

            // The pop on the spot: one short white-green light spike
            // on the hit, small numbers on purpose - the impact
            // already carries its pool and flare, and a big one here
            // is how a close wall greens the screen.
            SsgFlashAt(to, 6f, 7f, 0.13f, new Color(0.8f, 1f, 0.85f));

            echo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(echo.GetComponent<Collider>());
            echo.name = "RIFTIX_Bfg10kShockRing";
            echo.transform.position = to + front.normalized * 0.3f;
            echo.transform.rotation = Quaternion.FromToRotation(Vector3.up, front.normalized);

            Renderer echoRenderer = echo.GetComponent<Renderer>();

            if (echoRenderer != null)
            {
                echoMat = FinaleTransparentMaterial(new Color(0.8f, 1f, 0.85f, 0.8f), true);

                // Same wavefront band as the muzzle's blast front.
                if (echoMat != null)
                    echoMat.mainTexture = GetShockwaveTexture();

                if (echoMat != null)
                    SetFxMaterial(echoRenderer, echoMat);
                else
                {
                    Object.Destroy(echo);
                    echo = null;
                }
            }
            else
            {
                Object.Destroy(echo);
                echo = null;
            }

            // Tracked like the muzzle's blast front, so a coroutine
            // killed mid-flight cannot strand a wide ring in the
            // room - the orphan sweep owns it too.
            if (echo != null)
                TrackBfg10kFx(echo);

            impact = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.Destroy(impact.GetComponent<Collider>());
            impact.name = "RIFTIX_Bfg10kImpactRing";
            impact.transform.position   = to + front.normalized * 0.6f;
            impact.transform.rotation   = Quaternion.FromToRotation(Vector3.up, front.normalized);

            Renderer impactRenderer = impact.GetComponent<Renderer>();

            if (impactRenderer != null)
            {
                impactMat = FinaleTransparentMaterial(new Color(0.7f, 1f, 0.7f, 0.6f), true);

                // The wall shock reads as a ring biting INTO the
                // surface, not a painted disc.
                if (impactMat != null)
                    impactMat.mainTexture = GetShockwaveTexture();

                if (impactMat != null)
                    SetFxMaterial(impactRenderer, impactMat);
                else
                {
                    Object.Destroy(impact);
                    impact = null;
                }
            }
            else
            {
                Object.Destroy(impact);
                impact = null;
            }
        }

        // Crackling flecks riding the line: six short bright bites
        // that jump to fresh spots along the beam several times a
        // second, so the beam reads as ARCS running its length
        // rather than a painted bar - the detail that separates a
        // glow tube from a live beam. Children of the beam, so one
        // destroy takes the lot.
        GameObject[] flecks   = new GameObject[6];
        Material[]   fleckMat = new Material[6];

        for (int i = 0; i < flecks.Length; i++)
        {
            GameObject fleck = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(fleck.GetComponent<Collider>());
            fleck.name = "RIFTIX_Bfg10kFleck";
            fleck.transform.SetParent(beam.transform, false);

            Renderer fleckRenderer = fleck.GetComponent<Renderer>();

            if (fleckRenderer != null)
            {
                // TRANSPARENT, not opaque: these run through the
                // camera fade like every other surface here, so a
                // fleck that lands near your face dims instead of
                // flashing a green square at it. Glow texture on
                // top: a hard-edged square was the AI tell - these
                // are arcs of light, so they get soft edges.
                fleckMat[i] = FinaleTransparentMaterial(new Color(1f, 1f, 0.9f, 0.95f), true);

                if (fleckMat[i] != null)
                {
                    fleckMat[i].mainTexture = Bfg10kGlowTexture();
                    SetFxMaterial(fleckRenderer, fleckMat[i]);
                }
            }

            if (fleckMat[i] == null)
            {
                Object.Destroy(fleck);
                flecks[i] = null;
            }
            else
            {
                flecks[i] = fleck;
            }
        }

        // The mouth's afterglow: the barrel keeps burning for a
        // beat after the shot leaves, swelling slightly as it cools
        // and gone inside a second and a quarter - the gun reads as
        // having DISCHARGED rather than switched off.
        GameObject after       = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.Destroy(after.GetComponent<Collider>());
        after.name = "RIFTIX_Bfg10kAfter";
        after.transform.position   = from;
        after.transform.localScale = Vector3.one * (Bfg10kShotGlow * 1.6f);

        Material afterMat = null;
        Renderer afterRenderer = after.GetComponent<Renderer>();

        if (afterRenderer != null)
        {
            afterMat = FinaleTransparentMaterial(new Color(0.6f, 1f, 0.6f, 0.55f), true);

            if (afterMat != null)
                SetFxMaterial(afterRenderer, afterMat);
            else
            {
                Object.Destroy(after);
                after = null;
            }
        }

        TrackBfg10kFx(beam);

        if (flash != null)
            TrackBfg10kFx(flash);

        if (flare != null)
            TrackBfg10kFx(flare);

        if (pool != null)
            TrackBfg10kFx(pool.gameObject);

        if (ring != null)
            TrackBfg10kFx(ring);

        float born = Time.time;
        float fleckNext = Time.time + 0.1f;

        while (Time.time - born < Bfg10kShotLife && beam != null && Alive(gunId))
        {
            Vector3 span   = to - from;
            float   length = span.magnitude;

            if (length > 0.05f)
            {
                // ONE steady line. The old 26 Hz width jitter made
                // the beam shimmer apart into dashes, so it read as
                // a shot, then another shot, instead of a single
                // long beam. Slow ORGANIC breath only - Perlin, so
                // the width wanders like live current instead of
                // ticking on a sine.
                float crackle = 1f + 0.10f *
                        (Mathf.PerlinNoise(Time.time * 4.5f, 7.7f) - 0.5f);

                // Fast brightness flicker over the width breath -
                // light never holds steady, and a beam that does
                // reads as a texture pasted on the scene.
                float flick = 0.82f + 0.18f *
                        Mathf.PerlinNoise(Time.time * 16f, 3.3f);

                // The eye, resolved ONCE per frame for every
                // billboard below - Camera.main is not free and the
                // knots, the surge and the flecks all need it.
                bool hasEye = Bfg10kEye(out Vector3 fxEye);

                // The boil: noise racing from muzzle to wall frame
                // by frame - the energy never sits still.
                Bfg10kBoil(sheathMat, Bfg10kStripFrames());
                Bfg10kScroll(sheathMat, 0.9f);

                beam.transform.position = from + span * 0.5f;
                beam.transform.rotation = Quaternion.LookRotation(span / length);

                if (glow != null)
                {
                    Bfg10kSizeGlow(glow.transform, Bfg10kShotGlow * crackle, length);
                }

                // Never solid green from in here: the sheath fades
                // out as the eye approaches the line.
                Bfg10kFadeSheath(sheathMat, from, to,
                        Bfg10kShotGlow * crackle, 0.55f * flick);

                // The hot inner line rides inside the wide glow -
                // narrower, brighter, boiling a quarter-phase
                // behind the outer layer.
                if (glowIn != null)
                {
                    Bfg10kSizeGlow(glowIn.transform,
                            Bfg10kShotGlow * 0.6f * crackle, length);
                }

                if (innerMat != null)
                {
                    Bfg10kBoil(innerMat, Bfg10kStripFrames(), 2);
                    Bfg10kScroll(innerMat, 2f);
                    Bfg10kFadeSheath(innerMat, from, to,
                            Bfg10kShotGlow * 0.6f * crackle, 0.68f * flick);
                }

                // The core writhes: fresh offsets every ninth of a
                // second - arcs SNAP, they do not glide.
                if (knots != null)
                {
                    float snap = Mathf.Floor(Time.time * 9f);

                    for (int i = 0; i < knots.Length; i++)
                    {
                        if (knots[i] == null)
                            continue;

                        float ox = Mathf.PerlinNoise(snap * 1.7f, i * 13.1f) - 0.5f;
                        float oy = Mathf.PerlinNoise(snap * 1.7f + 50f, i * 13.1f) - 0.5f;
                        float side = Bfg10kShotGlow * crackle * 0.16f;

                        knots[i].transform.localPosition = new Vector3(
                                ox * side, oy * side,
                                length * ((i + 0.5f) / knots.Length));
                        knots[i].transform.localScale =
                                Vector3.one * (Bfg10kShotCore * 1.7f);

                        if (hasEye)
                        {
                            Vector3 toEye = fxEye - knots[i].transform.position;

                            if (toEye.sqrMagnitude > 0.0001f)
                                knots[i].transform.rotation =
                                        Quaternion.LookRotation(toEye.normalized);
                        }

                        if (knotMat != null && knotMat[i] != null)
                        {
                            Bfg10kFadeSheath(knotMat[i], from, to,
                                    Bfg10kShotGlow * 0.5f,
                                    0.62f + 0.3f * Mathf.PerlinNoise(snap * 3.1f, i * 5.9f));
                        }
                    }
                }

                if (surge != null)
                {
                    // One knot a half second: mouth to impact, then
                    // back to the mouth for the next one.
                    float run = Mathf.Repeat((Time.time - born) * 2f, 1f);

                    surge.transform.localPosition = Vector3.forward * (length * (run - 0.5f));
                    surge.transform.localScale =
                            Vector3.one * (Bfg10kShotCore * 2.4f);

                    if (hasEye)
                    {
                        Vector3 toEye = fxEye - surge.transform.position;

                        if (toEye.sqrMagnitude > 0.0001f)
                            surge.transform.rotation =
                                    Quaternion.LookRotation(toEye.normalized);
                    }
                }

                if (flare != null)
                {
                    // The wall entry point breathing while the beam
                    // burns into it.
                    float breathe = 1f + 0.25f * Mathf.Sin(Time.time * 14f);
                    flare.transform.localScale = Vector3.one * (3.2f * Bfg10kScale * breathe);
                }

                if (flareMat != null)
                {
                    // Same camera fade as the sheath: a three metre
                    // flare in your face painted the sky green too.
                    // Distance to the hit point picks the alpha.
                    float flareRadius = flare != null
                                                    ? flare.transform.localScale.x * 0.5f
                                                    : 1.6f;

                    Bfg10kFadeSheath(flareMat, to, to, flareRadius,
                            0.5f + 0.3f * Mathf.PerlinNoise(Time.time * 20f, 8.2f));
                }

                if (core != null)
                {
                    core.transform.localScale =
                            new Vector3(Bfg10kShotCore * crackle, Bfg10kShotCore * crackle, length);
                }

                if (coreMat != null)
                    Bfg10kBoil(coreMat, Bfg10kPlasmaFrames());

                if (pool != null)
                {
                    // The wall flickers under the hit - same crackle
                    // rhythm as the beam, so light and line agree.
                    // Small numbers: this is a pool on the wall, not
                    // a searchlight over the map.
                    pool.intensity = (5f + 3f * Mathf.PerlinNoise(Time.time * 26f, 3.7f)) * Bfg10kScale;
                }

                if (beamLight != null)
                {
                    // The light along the beam breathes with the
                    // line itself - light and beam agree, and the
                    // world it crosses pulses green-white while it
                    // burns.
                    beamLight.intensity =
                            (2.5f + 1.5f * Mathf.PerlinNoise(Time.time * 26f, 7.4f)) * Bfg10kScale;
                }

                if (flash != null)
                {
                    // Swell hard, coast, and be gone: a quarter of
                    // a second of white-hot muzzle bloom, then the
                    // beam owns the frame on its own.
                    float fage = (Time.time - born) / 0.28f;

                    if (fage >= 1f)
                    {
                        Object.Destroy(flash);
                        flash    = null;
                        flashMat = null;
                    }
                    else
                    {
                        float ease = 1f - (1f - fage) * (1f - fage);
                        float size = Mathf.Lerp(
                                Bfg10kShotGlow * 1.4f, Bfg10kShotGlow * 5.5f, ease);

                        flash.transform.localScale = Vector3.one * size;

                        if (flashMat != null)
                        {
                            Bfg10kFadeSheath(flashMat, from, from,
                                    flash.transform.lossyScale.x * 0.5f,
                                    0.95f * (1f - fage));
                        }
                    }
                }

                if (ring != null)
                {
                    // The blast front leaving the barrel: eased so it
                    // departs hard and coasts, the way a shockwave
                    // actually moves, and gone inside a second.
                    float age = (Time.time - born) / 0.85f;

                    if (age >= 1f)
                    {
                        bfg10kBeams.Remove(ring);
                        Object.Destroy(ring);
                        ring = null;
                    }
                    else
                    {
                        // Named ringSpan, not span: the beam axis
                        // already owns that name further up this
                        // block and C# forbids the shadow.
                        float ringSpan = Mathf.Lerp(6f, 45f, 1f - (1f - age) * (1f - age));

                        // Cylinder radius rides X/Z, its height rides Y.
                        ring.transform.localScale = new Vector3(ringSpan, 1.5f, ringSpan);

                        if (ringMat != null)
                        {
                            // Same camera fade as everything else: a
                            // sheet this wide in your face would be a
                            // green screen, so distance picks alpha.
                            Bfg10kFadeSheath(ringMat,
                                    ring.transform.position, ring.transform.position,
                                    ringSpan * 0.5f, 0.45f * (1f - age));
                        }
                    }
                }

                // The three flecks jump together several times a
                // second: fresh spots along the line, fresh bite
                // lengths, brightness that stutters - arcs cracking
                // down the beam rather than a texture painted on
                // it. Positions are beam-LOCAL, so they ride
                // wherever the line points.
                // Jump on the cadence, FACE and fade every frame: a
                // quad held edge-on for a tenth of a second pops out
                // of view, and a VR head moves faster than that.
                for (int i = 0; i < flecks.Length; i++)
                {
                    if (flecks[i] == null)
                        continue;

                    if (Time.time >= fleckNext)
                    {
                        float at = UnityEngine.Random.Range(-0.46f, 0.46f) * length;

                        // Off the axis as well as along it: arcs
                        // that dance around the tube's edge read as
                        // branching lightning, not dashes painted
                        // down the middle of a bar.
                        float side = Bfg10kShotGlow * crackle * 0.3f;

                        flecks[i].transform.localPosition = new Vector3(
                                UnityEngine.Random.Range(-side, side),
                                UnityEngine.Random.Range(-side, side),
                                at);
                        flecks[i].transform.localScale =
                                Vector3.one * (Bfg10kShotCore * 1.5f);
                    }

                    if (hasEye)
                    {
                        Vector3 toEye = fxEye - flecks[i].transform.position;

                        if (toEye.sqrMagnitude > 0.0001f)
                            flecks[i].transform.rotation =
                                    Quaternion.LookRotation(toEye.normalized);
                    }

                    Bfg10kFadeSheath(fleckMat[i], from, to,
                            Bfg10kShotGlow * 0.5f,
                            0.85f * Mathf.PerlinNoise(Time.time * 31f, i * 7.3f));
                }

                if (Time.time >= fleckNext)
                    fleckNext = Time.time + 0.1f;

                // The shock pushing into the wall: eases out hard,
                // thins as it goes, gone in three quarters of a
                // second - and it fades if your eye gets near the
                // impact so it can never green the screen from
                // close range.
                if (impact != null)
                {
                    float shock = (Time.time - born) / 0.75f;

                    if (shock >= 1f)
                    {
                        bfg10kBeams.Remove(impact);
                        Object.Destroy(impact);
                        impact = null;
                    }
                    else
                    {
                        float push = 1f - (1f - shock) * (1f - shock);
                        float r    = Mathf.Lerp(1.5f, 6f * Bfg10kScale, push);

                        impact.transform.localScale = new Vector3(r * 2f, 0.4f, r * 2f);

                        if (impactMat != null)
                        {
                            Bfg10kFadeSheath(impactMat,
                                    impact.transform.position, impact.transform.position,
                                    1.5f * Bfg10kScale, 0.6f * (1f - shock));
                        }
                    }
                }

                // The wider shock rolling ACROSS the surface behind
                // the pushing ring: it out-runs that ring, thins as
                // it goes and is gone inside half a second - the
                // green shockwave the reference footage throws over
                // its target, on the same camera fade as everything
                // else here so close range can never green the view.
                if (echo != null)
                {
                    float roll = (Time.time - born) / 0.55f;

                    if (roll >= 1f)
                    {
                        bfg10kBeams.Remove(echo);
                        Object.Destroy(echo);
                        echo = null;
                    }
                    else
                    {
                        float er = Mathf.Lerp(1f, 11f * Bfg10kScale,
                                1f - (1f - roll) * (1f - roll));

                        echo.transform.localScale = new Vector3(er * 2f, 0.22f, er * 2f);

                        if (echoMat != null)
                        {
                            Bfg10kFadeSheath(echoMat,
                                    echo.transform.position, echo.transform.position,
                                    3f * Bfg10kScale, 0.75f * (1f - roll));
                        }
                    }
                }

                // The mouth cooling off: the afterglow swells a
                // touch as it dies, alpha running to nothing over
                // just over a second.
                if (after != null)
                {
                    float cool = (Time.time - born) / 1.2f;

                    if (cool >= 1f)
                    {
                        bfg10kBeams.Remove(after);
                        Object.Destroy(after);
                        after = null;
                    }
                    else
                    {
                        after.transform.localScale =
                                Vector3.one * (Bfg10kShotGlow * (1.6f + 0.8f * cool));

                        if (afterMat != null)
                        {
                            Bfg10kFadeSheath(afterMat, from, from,
                                    Bfg10kShotGlow, 0.55f * (1f - cool));
                        }
                    }
                }
            }

            yield return null;
        }

        bfg10kBeams.Remove(beam);

        if (beam != null)
            Object.Destroy(beam);

        if (pool != null)
        {
            bfg10kBeams.Remove(pool.gameObject);
            Object.Destroy(pool.gameObject);
        }

        if (flare != null)
        {
            bfg10kBeams.Remove(flare);
            Object.Destroy(flare);
        }

        if (ring != null)
        {
            bfg10kBeams.Remove(ring);
            Object.Destroy(ring);
        }

        if (impact != null)
        {
            bfg10kBeams.Remove(impact);
            Object.Destroy(impact);
        }

        if (echo != null)
        {
            bfg10kBeams.Remove(echo);
            Object.Destroy(echo);
        }

        if (after != null)
        {
            bfg10kBeams.Remove(after);
            Object.Destroy(after);
        }

        // The materials were born with this shot; take them with it
        // so repeated firings do not pile detached materials up in
        // the scene.
        if (impactMat != null)
            Object.Destroy(impactMat);

        if (echoMat != null)
            Object.Destroy(echoMat);

        if (afterMat != null)
            Object.Destroy(afterMat);

        for (int i = 0; i < fleckMat.Length; i++)
        {
            if (fleckMat[i] != null)
                Object.Destroy(fleckMat[i]);
        }
    }

    // Everything in the air dies with the gun that fired it: beams,
    // the charge orb and the charge clock, so the button reads OFF
    // with nothing left glowing in the room.
    private static void DropBfg10kFX()
    {
        foreach (GameObject beam in bfg10kBeams)
        {
            if (beam != null)
                Object.Destroy(beam);
        }

        bfg10kBeams.Clear();

        DropBfg10kCharge();
    }

    // ---------------------------------------------------------------------
    // The DOOM - The Dark Ages saw shield, built by BuildShieldBundle in
    // the 6000.2.9f1 bundle project and committed under bundles/riftix_
    // shield. Same Console asset run as the scythe (spawn, colliders out,
    // left-hand anchor, 12 s re-anchor for late downloaders) plus a tick
    // that owns everything else:
    //   - the pose is re-fitted EVERY frame (a one-shot fit landed the
    //     shield somewhere else every VR session), the room hears it
    //     four times a second;
    //   - left trigger held = rings Spin + the real chainsaw loop on
    //     the Sound child, release = Idle (the empty default state -
    //     there is no stopanimation command) and the sound stops;
    //   - left grip pressed = the handle latch swings open through
    //     asset-submove (the Animator never binds the bone, so the
    //     rings keep spinning under it) and the fit stands down: the
    //     shield goes rigid to the controller, aimable at any angle;
    //   - grip released = latch closes and it throws along its own
    //     face, bounding off up to three hard surfaces with a spark
    //     burst and a light flash on each, then boomerangs home;
    //   - a revving disc held against a wall grinds sparks too.
    // The wrapper's origin is the middle of the grip bar and its +Z
    // is the face, so the fit puts the palm on the grip and turns the
    // face out to the side of the arm.
    // ---------------------------------------------------------------------

    private const string ShieldBundle = "riftix_shield";
    private const string ShieldAsset  = "ShieldRiftix";

    // Object names Console finds under the wrapper: the child carrying
    // the Animator (asset-playanimation) and the looping AudioSource
    // (asset-playsound / asset-stopsound). The other two are one-shots
    // with their own baked clips: the metal grab as the shield leaves
    // the back, and the metallic tinge when the revving saw bites a
    // wall - separate sources so each can play over the chainsaw loop.
    private const string ShieldAnimChild        = "shield";
    private const string ShieldSoundChild       = "Sound";
    private const string ShieldGrabSoundChild   = "GrabSound";
    private const string ShieldSparkSoundChild  = "SparkSound";

    // The grip bar's root bone, reached by asset-submove. The
    // Animator's clips never bind it, so the latch runs beside the
    // Spin state instead of through it.
    private const string ShieldHandlePath =
            "shield/Joints/origin/handle_attachment_part01_md/handle_part02_md";

    // Latch swing from the prefab dump: the bar hangs down from its
    // root at the shield's mid-plane, and the open rotates it about
    // the handle bone's own forward. The old -30 swung the free end
    // UP through the plate - the handle poking out the top of the
    // shield he saw on grip - so the sign is flipped: +30 sends it
    // the other way, down and back off the plate.
    private const float ShieldHandleOpenDeg = 30f;

    // How long a pose blend runs: grip pulls it out of the back into
    // the hand, the catch drops it back onto the back - both ease in
    // rather than teleporting. The latch snapping shut rides on the
    // same clock.
    private const float ShieldGrabBlendSec = 0.2f;

    // Back mount: where the shield lives between throws - behind the
    // shoulders (head height minus this much, this far back), face
    // turned 180 so the plate lies against your back with the grip
    // bar outward. Head yaw only, same trusted source as the old
    // carry fit, so it turns with you.
    private static readonly Vector3 ShieldBackOffset = new Vector3(0f, -0.34f, -0.32f);

    // BindObject's anchor slots: 0 head, 1 left hand, 2 right hand, 3 body.
    private const int ShieldAnchor = 1;

    // Where the fist lands on the shield: the middle of the VISIBLE
    // brown bar in wrapper space, measured off the built prefab (the
    // bronze-brown grip runs y -0.162..+0.083 below the black
    // bracket). The wrapper origin sits at the bone line's middle
    // instead, which parked the fist at the bar's top edge - not on
    // the handle like the game.
    private static readonly Vector3 ShieldGripLocal = new Vector3(0f, -0.04f, 0f);

    // The starter T (the chainsaw pull-cord grip) on the shield's
    // back, likewise measured: geometry box x 0.171..0.219,
    // y -0.058..0.023, z -0.036..-0.010 - this is its middle. The
    // RIGHT hand reaches it to start the saw.
    private static readonly Vector3 ShieldStarterLocal =
            new Vector3(0.195f, -0.017f, -0.023f);

    private static int  shieldAssetId = -1;
    private static bool shieldTriggerWasHeld;
    private static bool shieldSpinRunning;
    private static bool shieldGripWasHeld;
    private static bool shieldRStartWasHeld;

    // Flight state for the throw: while this is up, ShieldThrow owns the
    // pose and the fit backs off. The epoch goes up on every spawn,
    // throw and removal so a stale flight coroutine from a dead shield
    // can never drive a new one (GetFreeAssetID reuses ids).
    private static bool shieldFlying;
    private static int  shieldThrowEpoch;

    // Throttles for the network half of the pose: the local transform
    // is written every frame, the room hears about it a few times a
    // second at rest and twenty times a second in the air.
    private static float shieldNextFitSync;
    private static float shieldNextFlySync;

    // Grab state: while the grip is held the handle is open and the
    // shield is welded to the controller through ShieldGrabPose - the
    // fit backs off, so it aims anywhere and waves with the arm.
    // Letting go closes the handle and shoots it out along its own
    // face. The handle epoch kills a latch anim that a quick re-grip
    // has overtaken.
    private static bool   shieldGrabbed;
    private static bool   shieldHandleRestKnown;
    private static int    shieldHandleEpoch;
    private static Quaternion shieldHandleRestLocal;

    // The lock-in blend: from the pose the carry parked at, into the
    // live controller pose, over ShieldGrabBlendSec.
    private static float      shieldGrabBlendStart;
    private static Vector3    shieldGrabFromPos;
    private static Quaternion shieldGrabFromRot;

    // A revving disc pressed into hard geometry throws sparks; the
    // throttle keeps a wall grind to a burst a few times a second.
    private static float shieldNextWallSpark;

    // The spark FX, built once at spawn instead of at the first wall:
    // Shader.Find, the particle texture and the whole ParticleSystem
    // setup mid-flight is the stutter the first bounce used to cost.
    private static Material   shieldSparkMaterial;
    private static GameObject shieldSparkTemplate;

    public static string ShieldDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("DOOM Shield");

        return
                $"DOOM Shield: {(button != null && button.enabled
                                              ? "<color=green>ON</color>"
                                              : "<color=red>OFF</color>")}";
    }

    public static void SpawnShield()
    {
        if (!CanSpawn(out string reason))
        {
            SetSwitchOff("DOOM Shield");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (shieldAssetId >= 0)
            return;

        shieldAssetId = GTConsole.GetFreeAssetID();

        // Spawn first; every command after it waits for the asset to exist
        // (Console gives each one up to ten seconds). Left hand, colliders
        // out - a held collider lets you climb your own gear. No sound on
        // spawn: the rings idle in the Animator until ShieldTick sees the
        // left trigger go down.
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, ShieldBundle, ShieldAsset,
                shieldAssetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, shieldAssetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, shieldAssetId, ShieldAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, shieldAssetId,
                Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, shieldAssetId,
                Quaternion.identity);

        NotifiLib.SendNotification("DOOM shield on your back. Left grip pulls it into the lock - let go to throw. Trigger revs the saw while you hold it.");

        shieldTriggerWasHeld = false;
        shieldSpinRunning     = false;
        shieldGripWasHeld     = false;
        shieldRStartWasHeld   = false;
        shieldFlying          = false;
        shieldGrabbed         = false;
        shieldHandleRestKnown = false;
        shieldThrowEpoch++;
        shieldHandleEpoch++;
        shieldNextFitSync     = 0f;
        shieldNextWallSpark   = 0f;
        shieldGrabBlendStart  = 0f;

        // Warm the spark FX now so the first wall hit of a flight
        // costs nothing.
        WarmShieldFX();

        CoroutineManager.Instance.StartCoroutine(ResendShield());
    }

    public static void RemoveShield()
    {
        DestroyAsset(shieldAssetId);

        shieldAssetId = -1;
        shieldTriggerWasHeld = false;
        shieldSpinRunning     = false;
        shieldGripWasHeld     = false;
        shieldRStartWasHeld   = false;
        shieldFlying          = false;
        shieldGrabbed         = false;
        shieldHandleRestKnown = false;
        shieldThrowEpoch++;
        shieldHandleEpoch++;
        shieldGrabBlendStart  = 0f;
    }

    // Left trigger, held: rings spin + chainsaw loops. Letting go plays
    // Idle (the controller's empty default - no stopanimation command
    // exists) and stops the sound. Edge-triggered so a held trigger
    // sends nothing twice, admin-gated like the BFG's fire. Only while
    // the shield is IN YOUR HAND - a plate holstered on the back does
    // not scream.
    //
    // Left grip: pressed pulls the shield off your back into the lock
    // (it eases over ShieldGrabBlendSec and the handle swings open),
    // released closes the handle and shoots it out along the direction
    // the controller pointed at that exact instant, so any angle you
    // were aiming at is the angle it leaves at. While grabbed the fit
    // stands down and the shield is rigid to the controller: aim it
    // anywhere, wave it up and down and side to side. A revving disc
    // also throws sparks off hard geometry it is pressed into.
    public static void ShieldTick()
    {
        bool held;
        bool grip;
        bool rHeld;

        try
        {
            held = ControllerInputPoller.TriggerFloat(XRNode.LeftHand) > 0.5f;
            grip = ControllerInputPoller.instance.leftControllerGripFloat > 0.5f;

            // The OTHER hand: either button reads as a pull on the
            // starter T, so a squeeze or a grab-pull both start it.
            rHeld = ControllerInputPoller.TriggerFloat(XRNode.RightHand) > 0.5f ||
                    ControllerInputPoller.instance.rightControllerGripFloat > 0.5f;
        }
        catch
        {
            return;
        }

        bool pressed = held && !shieldTriggerWasHeld;
        bool released = !held && shieldTriggerWasHeld;
        shieldTriggerWasHeld = held;

        bool gripPressed  = grip && !shieldGripWasHeld;
        bool gripReleased = !grip && shieldGripWasHeld;
        shieldGripWasHeld = grip;

        bool rPressed = rHeld && !shieldRStartWasHeld;
        shieldRStartWasHeld = rHeld;

        if (!Alive(shieldAssetId))
        {
            shieldSpinRunning = false;
            shieldGrabbed     = false;

            return;
        }

        // Mid-throw, ShieldThrow owns the pose and the grip edges: a
        // catch has to happen out of the air, not by mashing grip.
        if (shieldFlying)
            return;

        // No wall sparks: the grinding burst and its metallic tinge
        // are off by request - the saw just spins.

        // Trigger edges first: a squeeze of grip and trigger in the
        // same frame must not eat the rev. The rev only rides the
        // hand - a holstered plate on your back does not scream.
        if (pressed && !shieldSpinRunning && shieldGrabbed && HamburburData.LocalAdminAccess)
        {
            shieldSpinRunning = true;

            GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, shieldAssetId,
                    ShieldAnimChild, "Spin");
            GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, shieldAssetId,
                    ShieldSoundChild, null);
        }
        else if (released && shieldSpinRunning)
        {
            shieldSpinRunning = false;

            GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, shieldAssetId,
                    ShieldAnimChild, "Idle");
            GTConsole.ExecuteCommand("asset-stopsound", ReceiverGroup.All, shieldAssetId,
                    ShieldSoundChild);
        }

        // The pull start: the shield rides the LEFT hand, the RIGHT
        // hand reaches for the starter T on the shield's back - the
        // chainsaw cord grip - and pulls. Right trigger or grip within
        // a hand's reach of it toggles the saw, latched like a real
        // one: one pull starts it, the next stops it. The left
        // trigger keeps working as hold-to-run underneath.
        if (shieldGrabbed && rPressed && HamburburData.LocalAdminAccess &&
            ShieldRightHandNearStarter())
        {
            if (shieldSpinRunning)
            {
                shieldSpinRunning = false;

                GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, shieldAssetId,
                        ShieldAnimChild, "Idle");
                GTConsole.ExecuteCommand("asset-stopsound", ReceiverGroup.All, shieldAssetId,
                        ShieldSoundChild);
            }
            else
            {
                shieldSpinRunning = true;

                GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, shieldAssetId,
                        ShieldAnimChild, "Spin");
                GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, shieldAssetId,
                        ShieldSoundChild, null);
            }
        }

        if (gripPressed && !shieldGrabbed)
        {
            shieldGrabbed = true;

            // The metal grab: the hand closing on the handle bar the
            // moment the shield comes off the back - a one-shot on its
            // own source, so it lands over the chainsaw loop too.
            GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, shieldAssetId,
                    ShieldGrabSoundChild, null);

            // The blend eases out of the back mount into the lock.
            Transform grabbedT = GTConsole.ConsoleAssets[shieldAssetId].AssetObject.transform;
            shieldGrabBlendStart = Time.time;
            shieldGrabFromPos    = grabbedT.position;
            shieldGrabFromRot    = grabbedT.rotation;

            if (HamburburData.LocalAdminAccess)
            {
                CoroutineManager.Instance.StartCoroutine(ShieldHandleAnim(true));

                // Trigger already down when the shield lands in the
                // palm: the rev comes with it.
                if (held && !shieldSpinRunning)
                {
                    shieldSpinRunning = true;

                    GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All,
                            shieldAssetId, ShieldAnimChild, "Spin");
                    GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All,
                            shieldAssetId, ShieldSoundChild, null);
                }
            }

            return;
        }

        if (gripReleased && shieldGrabbed)
        {
            shieldGrabbed = false;

            CoroutineManager.Instance.StartCoroutine(ShieldHandleAnim(false));

            if (HamburburData.LocalAdminAccess)
                CoroutineManager.Instance.StartCoroutine(ShieldThrow(shieldAssetId, FreshThrowDir()));

            return;
        }

        // The pose is owned by whoever holds it: the grab while the
        // grip is down, the carry otherwise - and both run every
        // frame, because the anchor's rest pose differs per session
        // and a single fit could not be trusted to land in the same
        // place twice.
        if (shieldGrabbed)
            ShieldGrabPose(shieldAssetId);
        else
            ShieldFitOnce(shieldAssetId);
    }

    // Anyone still downloading the bundle when the spawn burst went out
    // drops the follow-ups, so re-anchor twelve seconds later; the
    // per-frame fit picks the pose up from there on its own.
    private static IEnumerator ResendShield()
    {
        int id = shieldAssetId;

        yield return new WaitForSeconds(12f);

        if (!Alive(id) || shieldAssetId != id)
            yield break;

        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, id);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, id, ShieldAnchor,
                PhotonNetwork.LocalPlayer.ActorNumber);

        // The re-anchor swaps the parent under the pose; the per-frame
        // fit in ShieldTick recomputes against it, and this clears the
        // sync throttle so the room hears the corrected pose at once.
        shieldNextFitSync = 0f;
    }

    // Is the RIGHT hand AT the starter? The T hangs a few centimetres
    // off the shield's back, so within a hand's reach of it (25 cm)
    // reads as pulling the cord - the shield is on the left hand, the
    // other hand does the starting.
    private static bool ShieldRightHandNearStarter()
    {
        try
        {
            if (!Alive(shieldAssetId))
                return false;

            Transform assetT = GTConsole.ConsoleAssets[shieldAssetId].AssetObject.transform;
            Vector3 starter = assetT.TransformPoint(ShieldStarterLocal);

            Transform right = null;

            if (VRRig.LocalRig != null)
                right = VRRig.LocalRig.rightHandTransform;

            if (right == null && GorillaTagger.Instance != null)
                right = GorillaTagger.Instance.rightHandTransform;

            if (right == null)
                return false;

            // The same hand node the grab pose parks on: the tracked
            // point, not the mesh child.
            Transform node = right.parent != null ? right.parent : right;

            return (node.position - starter).sqrMagnitude <= 0.25f * 0.25f;
        }
        catch
        {
            return false;
        }
    }

    // The lock-in: while the grip is held the shield is welded to
    // the controller - the pose is written here every frame, the
    // wrapper's origin (the middle of the grip bar) parked ON the
    // hand so your palm wraps the handle like the game. The rotation
    // is the menu's corrected hand aim - the tracker's pose times the
    // game's own handRotOffset, the same TrueLeftHand the platforms
    // point with: raw tracker forward is a different convention and
    // made every throw sail UP. The green face rides that aim, so
    // point the shield at the floor, release, and it goes straight
    // down; up, side to side, any angle there is. The first
    // ShieldGrabBlendSec eases out of the back mount into this one -
    // the shield coming off your back into the lock - and the room
    // hears the pose twenty times a second while you wave it.
    private static void ShieldGrabPose(int assetId)
    {
        if (!Alive(assetId))
            return;

        Transform assetT = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
        Transform parent = assetT.parent;

        if (parent == null)
            return;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.leftHandTransform == null ||
            localRig.leftHandTransform.parent == null)
            return;

        Quaternion handRot;

        try
        {
            Transform tracked = GorillaTagger.Instance != null
                    ? GorillaTagger.Instance.leftHandTransform : null;

            // The game's own offset converts the raw tracker pose into
            // where the hand actually points; without it the forward
            // is a different convention and the throw sails up. The
            // rig's hand bone is the fallback if the offset source is
            // missing, so the pose degrades instead of freezing.
            handRot = tracked != null
                    ? tracked.rotation * GTPlayer.Instance.LeftHand.handRotOffset
                    : localRig.leftHandTransform.rotation;
        }
        catch
        {
            handRot = localRig.leftHandTransform.rotation;
        }

        // Hand ON the brown bar: the fist parks where the VISIBLE
        // bar's middle is (ShieldGripLocal, measured off the built
        // prefab - the bronze-brown grip runs y -0.162..+0.083 under
        // the black bracket), not at the wrapper origin, which sits at
        // the bone line's middle and left the fist at the bar's TOP
        // EDGE. The origin parks backed off by that much so the bar's
        // middle lands in the palm instead.
        Quaternion worldRot = handRot;
        Vector3    worldPos = localRig.leftHandTransform.parent.position
                              - worldRot * ShieldGripLocal;

        float k = Mathf.Clamp01((Time.time - shieldGrabBlendStart) / ShieldGrabBlendSec);
        k = 1f - (1f - k) * (1f - k);   // ease out: a latch, not a teleport

        Vector3    pos = Vector3.Lerp(shieldGrabFromPos, worldPos, k);
        Quaternion rot = Quaternion.Slerp(shieldGrabFromRot, worldRot, k);

        Vector3    localPos = parent.InverseTransformPoint(pos);
        Quaternion localRot = Quaternion.Inverse(parent.rotation) * rot;

        assetT.localPosition = localPos;
        assetT.localRotation = localRot;

        if (Time.time < shieldNextFitSync)
            return;

        shieldNextFitSync = Time.time + 0.06f;

        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.Others, assetId, localPos);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.Others, assetId, localRot);
    }

    // The home: the shield rides your BACK between throws - behind
    // the shoulders, face turned 180 so the plate lies against you
    // with the grip bar outward, head yaw only so it turns with you.
    // It used to park on the palm and wave through your hand; on the
    // back nothing clips and the hand is free for the chainsaw.
    //
    // This runs every frame, not once: the anchor is live VR tracking,
    // so a pose fitted at spawn landed the shield somewhere else each
    // session (fine on PC, different place every time in the headset).
    // Computing against the asset's REAL parent every call makes the
    // pose the same everywhere. The local write is free; the room gets
    // the pose four times a second (the joiner sync reads the live
    // transform, so late arrivals follow too). A catch landing mid-
    // frame blends from the arrival pose into this one (the holster).
    private static void ShieldFitOnce(int assetId)
    {
        if (!Alive(assetId))
            return;

        Transform assetT = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
        Transform parent = assetT.parent;

        if (parent == null)
            return;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null)
            return;

        Transform head = localRig.headMesh.transform;

        Quaternion headYaw = Quaternion.Euler(0f, head.eulerAngles.y, 0f);

        Quaternion worldRotation = headYaw * Quaternion.Euler(0f, 180f, 0f);
        Vector3    worldCentre   = head.position + headYaw * ShieldBackOffset;

        float k = Mathf.Clamp01((Time.time - shieldGrabBlendStart) / ShieldGrabBlendSec);

        if (k < 1f)
        {
            k = 1f - (1f - k) * (1f - k);
            worldCentre  = Vector3.Lerp(shieldGrabFromPos, worldCentre, k);
            worldRotation = Quaternion.Slerp(shieldGrabFromRot, worldRotation, k);
        }

        Vector3    localPos = parent.InverseTransformPoint(worldCentre);
        Quaternion localRot = Quaternion.Inverse(parent.rotation) * worldRotation;

        assetT.localPosition = localPos;
        assetT.localRotation = localRot;

        if (Time.time < shieldNextFitSync)
            return;

        shieldNextFitSync = Time.time + 0.25f;

        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.Others, assetId, localPos);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.Others, assetId, localRot);
    }

    // The same parent-space conversion with the world pose handed in:
    // while it flies, the throw owns where the disc is. Goes out to the
    // room every frame it can (throttled to twenty a second) - at
    // eleven metres a second anything slower reads as teleporting.
    private static void ShieldFlyPose(int assetId, Vector3 worldPos, Quaternion worldRot)
    {
        if (!Alive(assetId))
            return;

        Transform assetT = GTConsole.ConsoleAssets[assetId].AssetObject.transform;
        Transform parent = assetT.parent;

        if (parent == null)
        {
            assetT.position = worldPos;
            assetT.rotation = worldRot;
        }
        else
        {
            assetT.localPosition = parent.InverseTransformPoint(worldPos);
            assetT.localRotation = Quaternion.Inverse(parent.rotation) * worldRot;
        }

        if (Time.time < shieldNextFlySync)
            return;

        shieldNextFlySync = Time.time + 0.05f;

        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.Others, assetId,
                assetT.localPosition);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.Others, assetId,
                assetT.localRotation);
    }

    // The DOOM throw, on the left grip: out of the hand along the
    // direction the controller pointed at the moment the grip let go
    // (read fresh - a quick tap still goes where you aimed), then
    // bounding off the hard surfaces it meets - every bounce spends
    // a spark burst on the wall - and once the speed is spent it
    // boomerangs into the live hand and settles onto the back mount.
    // The rings stay spun and the saw keeps screaming the whole way
    // out; the catch silsters it and parks the sound. Admin-gated
    // like the rest of it.
    private static IEnumerator ShieldThrow(int assetId, Vector3 dir)
    {
        if (!Alive(assetId) || shieldAssetId != assetId)
            yield break;

        int epoch = ++shieldThrowEpoch;
        shieldFlying = true;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null ||
            !Alive(assetId) || shieldAssetId != assetId)
        {
            shieldFlying = false;

            yield break;
        }

        Transform hand = localRig.leftHandTransform.parent;
        Transform head = localRig.headMesh.transform;

        Transform assetT = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

        Vector3 pos = assetT.position;

        // Any angle: the live controller forward handed in at the
        // release - straight down, straight up, sideways, behind you
        // - with the shield's own face as the fallback.
        if (dir.sqrMagnitude < 0.0001f)
            dir = assetT.forward;

        if (dir.sqrMagnitude < 0.0001f)
            dir = head.forward;

        dir.Normalize();

        Vector3 vel = dir * 11f;

        // Rev for the flight whatever the trigger says: rings Spin,
        // saw loops. The catch decides who owns the sound after.
        if (!shieldSpinRunning)
        {
            shieldSpinRunning = true;

            GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, assetId,
                    ShieldAnimChild, "Spin");
            GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, assetId,
                    ShieldSoundChild, null);
        }

        float born = Time.time;

        // Outbound: straight out - no more bounding off the walls.
        // The first hard surface it meets ENDS the outbound (nose to
        // the wall, no reflect, no spark) and sends it straight home;
        // with nothing in the way the clock does the same after a
        // second and a half.
        while (Alive(assetId) && shieldAssetId == assetId && epoch == shieldThrowEpoch &&
               Time.time - born < 1.5f)
        {
            float step = vel.magnitude * Time.deltaTime;

            if (step > 0.001f &&
                Physics.Raycast(pos, vel.normalized, out RaycastHit hit, step + 0.03f,
                                ConsoleUtils.NoInvisLayerMask()))
            {
                pos = hit.point - vel.normalized * 0.05f;
                break;
            }

            pos += vel * Time.deltaTime;

            ShieldFlyPose(assetId, pos, ShieldFlyRotation(vel, Time.time * 540f));
            yield return null;
        }

        if (!Alive(assetId) || shieldAssetId != assetId || epoch != shieldThrowEpoch)
        {
            shieldFlying = false;

            yield break;
        }

        // Home: a quick arc back into the hand it left.
        Vector3 from = pos;
        float   t    = 0f;

        while (Alive(assetId) && shieldAssetId == assetId && epoch == shieldThrowEpoch && t < 1f)
        {
            t += Time.deltaTime / 0.65f;

            Vector3 target = hand.position;
            Vector3 mid    = (from + target) * 0.5f + Vector3.up * 0.7f;
            float   k      = Mathf.Clamp01(t);

            pos = (1f - k) * (1f - k) * from + 2f * (1f - k) * k * mid + k * k * target;

            Vector3 toTarget = target - pos;

            ShieldFlyPose(assetId, pos,
                    toTarget.sqrMagnitude > 0.0001f
                            ? ShieldFlyRotation(toTarget, Time.time * 540f)
                            : ShieldFlyRotation(vel, Time.time * 540f));

            yield return null;
        }

        // Caught: the fit owns the pose again from the next frame,
        // easing the plate from the arrival pose onto the back mount
        // (the holster), and the sound goes back to the trigger.
        shieldFlying = false;
        shieldNextFitSync = 0f;

        if (!Alive(assetId) || shieldAssetId != assetId || epoch != shieldThrowEpoch)
            yield break;

        shieldGrabBlendStart = Time.time;
        shieldGrabFromPos    = assetT.position;
        shieldGrabFromRot    = assetT.rotation;

        // Holstered on the back: no hand on it, so nothing screams.
        if (shieldSpinRunning)
        {
            shieldSpinRunning = false;

            GTConsole.ExecuteCommand("asset-playanimation", ReceiverGroup.All, assetId,
                    ShieldAnimChild, "Idle");
            GTConsole.ExecuteCommand("asset-stopsound", ReceiverGroup.All, assetId,
                    ShieldSoundChild);
        }
    }

    // Where the hand points the instant the grip lets go, read fresh
    // (not the shield's stored pose): the tracker pose times the
    // game's handRotOffset - the same TrueLeftHand the grab pose
    // rides, so the throw leaves exactly along the green face. Raw
    // tracker forward is a different convention and sailed UP; the
    // rig hand bone and the head follow as fallbacks, and a zero
    // vector lets ShieldThrow fall back to the face normal.
    private static Vector3 FreshThrowDir()
    {
        try
        {
            Transform tracked = GorillaTagger.Instance != null
                    ? GorillaTagger.Instance.leftHandTransform : null;

            if (tracked != null)
                return tracked.rotation * GTPlayer.Instance.LeftHand.handRotOffset * Vector3.forward;
        }
        catch { }

        VRRig localRig = VRRig.LocalRig;

        if (localRig != null && localRig.leftHandTransform != null)
            return localRig.leftHandTransform.forward;

        if (localRig != null && localRig.headMesh != null)
            return localRig.headMesh.transform.forward;

        return Vector3.zero;
    }

    // Face along the flight (the wrapper's +Z is the face), rolled on
    // that axis so the disc spins like a blade through the air.
    private static Quaternion ShieldFlyRotation(Vector3 direction, float rollDeg)
    {
        Vector3 fwd = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
        Vector3 upRef = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > 0.98f
                                ? Vector3.forward
                                : Vector3.up;

        return Quaternion.LookRotation(fwd, upRef) * Quaternion.Euler(0f, 0f, rollDeg);
    }

    // Everything the spark burst needs, built once at spawn: the first
    // wall hit of a flight used to pay for Shader.Find, the particle
    // texture and a whole ParticleSystem setup on the spot, and that
    // hitch is what read as lag on the first bounce. The template is
    // parked inactive and cloned per burst.
    private static void WarmShieldFX()
    {
        if (shieldSparkTemplate != null)
            return;

        GetSteamParticleTexture();

        Shader shader =
                Shader.Find("Universal Render Pipeline/Particles/Unlit")
                ?? Shader.Find("Universal Render Pipeline/Particles/Lit")
                ?? Shader.Find("Particles/Standard Unlit")
                ?? Shader.Find("Legacy Shaders/Particles/Alpha Blended")
                ?? Shader.Find("Sprites/Default");

        if (shader != null)
        {
            shieldSparkMaterial = new Material(shader);
            shieldSparkMaterial.mainTexture = GetSteamParticleTexture();
        }

        GameObject template = new("RIFTIX_ShieldSparks");

        ParticleSystem ps = template.AddComponent<ParticleSystem>();

        ParticleSystem.MainModule main = ps.main;
        main.loop            = false;
        main.playOnAwake     = true;
        main.startLifetime   = new ParticleSystem.MinMaxCurve(0.2f, 0.55f);
        main.startSpeed      = new ParticleSystem.MinMaxCurve(2.2f, 6f);
        main.startSize       = new ParticleSystem.MinMaxCurve(0.01f, 0.035f);
        main.startColor      = new Color(1f, 0.93f, 0.7f);
        main.maxParticles    = 90;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = 1.1f;

        ParticleSystem.EmissionModule emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)70) });

        // A small sphere: the sparks scatter off the surface instead of
        // fanning off in one pre-set direction.
        ParticleSystem.ShapeModule shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius    = 0.04f;

        ParticleSystem.ColorOverLifetimeModule colorOverLife = ps.colorOverLifetime;
        colorOverLife.enabled = true;

        Gradient gradient = new();
        gradient.SetKeys(
                new[]
                {
                        new GradientColorKey(Color.white, 0f),
                        new GradientColorKey(new Color(1f, 0.85f, 0.4f), 0.45f),
                        new GradientColorKey(new Color(1f, 0.35f, 0.08f), 1f),
                },
                new[]
                {
                        new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f),
                        new GradientAlphaKey(0f, 1f),
                });
        colorOverLife.color = new ParticleSystem.MinMaxGradient(gradient);

        ParticleSystemRenderer burstRenderer = template.GetComponent<ParticleSystemRenderer>();

        if (shieldSparkMaterial != null)
            burstRenderer.material = shieldSparkMaterial;

        template.SetActive(false);
        shieldSparkTemplate = template;
    }

    // Metal on metal: a fist of hot sparks wherever the shield lands,
    // plus a short warm flash so the bounce reads in a dark arena. The
    // burst itself is a clone of the warmed template - no setup on the
    // spot - and the flash is one point light gone in two tenths, so a
    // three-bounce throw leaves nothing behind.
    private static void ShieldSparkBurst(Vector3 point, Vector3 normal)
    {
        if (shieldSparkTemplate == null)
            WarmShieldFX();

        if (shieldSparkTemplate != null)
        {
            GameObject burst = Object.Instantiate(shieldSparkTemplate,
                    point + normal * 0.02f, Quaternion.identity);
            burst.SetActive(true);

            Object.Destroy(burst, 1.2f);
        }

        GameObject flash = new("RIFTIX_ShieldSparkFlash");
        flash.transform.position = point + normal * 0.06f;

        Light light = flash.AddComponent<Light>();
        light.type      = LightType.Point;
        light.color     = new Color(1f, 0.75f, 0.35f);
        light.range     = 2.6f;
        light.intensity = 4.5f;
        light.shadows   = LightShadows.None;

        Object.Destroy(flash, 0.18f);
    }

    // The revving disc pressed into hard geometry: cast from the disc
    // centre out along the face and spend a burst on whatever answers.
    // Throttled, so grinding along a wall sparks a few times a second
    // instead of sixty, and only while the rings are actually turning.
    private static void ShieldWallSparks(int assetId)
    {
        if (Time.time < shieldNextWallSpark || !Alive(assetId))
            return;

        Transform t = GTConsole.ConsoleAssets[assetId].AssetObject.transform;

        // The forward ray is the PROXIMITY test - is the saw grinding
        // on something within a quarter metre - and the burst spends
        // AT THE HIT POINT on that surface: a burst at the disc hub
        // hung in mid-air between the saw and the wall, on nothing
        // solid, which is exactly what looked broken. The metal tinge
        // rides a dedicated one-shot source so it plays over the
        // chainsaw loop.
        Vector3 origin = t.position + t.up * 0.069f;

        if (!Physics.Raycast(origin, t.forward, out RaycastHit hit, 0.25f,
                             ConsoleUtils.NoInvisLayerMask()))
            return;

        shieldNextWallSpark = Time.time + 0.13f;
        ShieldSparkBurst(hit.point, hit.normal);

        GTConsole.ExecuteCommand("asset-playsound", ReceiverGroup.All, assetId,
                ShieldSparkSoundChild, null);
    }

    private static Transform FindShieldHandle(int assetId) =>
            Alive(assetId)
                    ? GTConsole.ConsoleAssets[assetId].AssetObject.transform.Find(ShieldHandlePath)
                    : null;

    // The latch: grip press swings the bar open - held as long as you
    // like - grip release folds it shut as the shield leaves the hand.
    // Driven straight on the bone through asset-submove: the Animator
    // never binds it, so the rings keep spinning underneath and the
    // two never fight. Submove works in world space, so each step
    // converts the local pose it is animating.
    private static IEnumerator ShieldHandleAnim(bool open)
    {
        int assetId = shieldAssetId;
        int epoch   = ++shieldHandleEpoch;

        // The bone only exists once the asset itself has landed.
        Transform bone  = null;
        float    giveUp = Time.time + 8f;

        while (Alive(assetId) && shieldAssetId == assetId && epoch == shieldHandleEpoch &&
               Time.time < giveUp)
        {
            bone = FindShieldHandle(assetId);

            if (bone != null)
                break;

            yield return null;
        }

        if (bone == null || !Alive(assetId) || shieldAssetId != assetId ||
            epoch != shieldHandleEpoch)
            yield break;

        // Rest is what the model ships at: the first latch captures
        // it, every close returns to it.
        if (!shieldHandleRestKnown)
        {
            shieldHandleRestLocal = bone.localRotation;
            shieldHandleRestKnown = true;
        }

        Quaternion fromLocal = bone.localRotation;
        Quaternion toLocal = open
                ? shieldHandleRestLocal * Quaternion.AngleAxis(ShieldHandleOpenDeg, Vector3.forward)
                : shieldHandleRestLocal;

        float dur       = 0.25f;
        float t         = 0f;
        float nextSync  = 0f;

        while (t < 1f && Alive(assetId) && shieldAssetId == assetId && epoch == shieldHandleEpoch)
        {
            t += Time.deltaTime / dur;

            float k = Mathf.Clamp01(t);
            k = 1f - (1f - k) * (1f - k);   // ease out: a latch, not a teleport

            Quaternion local = Quaternion.Slerp(fromLocal, toLocal, k);
            bone.localRotation = local;

            if (Time.time >= nextSync)
            {
                nextSync = Time.time + 0.08f;

                GTConsole.ExecuteCommand("asset-submove", ReceiverGroup.Others, assetId,
                        ShieldHandlePath, (Vector3?)null, bone.parent.rotation * local);
            }

            yield return null;
        }

        if (!Alive(assetId) || shieldAssetId != assetId || epoch != shieldHandleEpoch)
            yield break;

        bone.localRotation = toLocal;

        GTConsole.ExecuteCommand("asset-submove", ReceiverGroup.Others, assetId,
                ShieldHandlePath, (Vector3?)null, bone.parent.rotation * toLocal);
    }

    // ---------------------------------------------------------------------
    // Demon Domain: the red/black arena from the "Demon Scarlet" video. A
    // black floor with a glowing red rim, a sigil eye spinning in the
    // middle, six obsidian pillars carrying red orbs, a pulsing red heart
    // light and embers climbing out of the stone. Pressing it plants the
    // arena five metres ahead, steps you into the middle of it, fits devil
    // horns onto your crown and a crucible sword into your left palm, calls
    // a wendigo bodyguard out to the ring and paints your own rig black
    // with white eyes - repainted every couple of seconds, because the game
    // re-syncs rig materials under it. The arena, the horns and the sword
    // share one bundle, so their spawns go out in turn: two asset-spawns
    // from one bundle in flight at once get the second copy rejected. The
    // summon pair below pulls a picked player into the ring with the
    // admin-only "tp" - only your own rig is ever repainted, theirs is
    // never touched.
    // ---------------------------------------------------------------------

    private const string DomainBundle      = "domain";
    private const string DomainArenaAsset  = "DomainArena";
    private const string DomainHornsAsset  = "DomainHorns";
    private const string DomainSwordAsset  = "DomainSword";
    private const string DomainGuardBundle = "wendigo";
    private const string DomainGuardAsset  = "Wendigo";

    // BindObject's anchor slots: 0 head, 1 left hand.
    private const int DomainHornsAnchor = 0;
    private const int DomainSwordAnchor = 1;

    // The wendigo ships 8.21 m tall for its own button; the bodyguard
    // stands at 0.65 of that - still a head above the pillars.
    private const float DomainGuardScale = 0.65f;

    // How far ahead the arena is planted, and how far out into the ring
    // (the floor reaches 4.5 m, the pillars sit at 4.15) the guard stands.
    private const float DomainSpawnDistance = 5f;
    private const float DomainGuardRadius   = 3f;

    private static int      domainArenaId = -1;
    private static int      domainHornsId = -1;
    private static int      domainSwordId = -1;
    private static int      domainGuardId = -1;
    private static int      domainEpoch;
    private static Vector3  domainCenter   = Vector3.zero;
    private static Vector3  domainForward  = Vector3.forward;
    private static Vector3  domainGuardPos = Vector3.zero;
    private static Quaternion domainArenaRot = Quaternion.identity;
    private static Quaternion domainGuardRot = Quaternion.identity;
    private static int      summonTargetIndex;

    // Your rig's paint, kept so it can be put back: the original materials
    // beside the black/white copies standing in for them.
    private static readonly List<DomainRigPart> domainRigParts = new();

    private static readonly Dictionary<Material, Material> domainTintBlack = new();
    private static readonly Dictionary<Material, Material> domainTintWhite = new();

    private sealed class DomainRigPart
    {
        public Renderer   Renderer;
        public Material[] Original;
        public Material[] Tinted;
    }

    public static string DomainDisplay()
    {
        ButtonInfo button = Buttons.GetIndex("Demon Domain");

        return
                $"Demon Domain: {(button != null && button.enabled
                                        ? "<color=green>ON</color>"
                                        : "<color=red>OFF</color>")}";
    }

    public static void SpawnDomain()
    {
        if (!CanSpawn(out string reason))
        {
            // Saved switch states replay at startup before a room exists;
            // a real press gets the refusal reason.
            SetSwitchOff("Demon Domain");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification(reason);

            return;
        }

        if (domainArenaId >= 0)
            return;

        VRRig     localRig = VRRig.LocalRig;
        Transform head     = localRig != null && localRig.head != null && localRig.head.rigTarget != null
                                 ? localRig.head.rigTarget.transform
                                 : null;

        if (head == null)
        {
            SetSwitchOff("Demon Domain");

            if (!Preferences.RestoringButtonStates)
                NotifiLib.SendNotification("Could not find your head - try again inside a room.");

            return;
        }

        Vector3 forward = head.forward;
        forward.y = 0f;

        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;

        forward.Normalize();

        // The arena is planted a few metres in front of you, standing on
        // whatever is under that spot; its floor's top sits exactly on the
        // ground point, so that point is also the standing spot inside.
        Vector3 ahead    = head.position + forward * DomainSpawnDistance;
        Vector3 position = ahead;

        if (Physics.Raycast(ahead, Vector3.down, out RaycastHit hit, 20f))
            position.y = hit.point.y;
        else
            position.y = head.position.y - 2f;

        Vector3 toPlayer = head.position - position;
        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude < 0.0001f)
            toPlayer = forward;

        toPlayer.Normalize();

        Quaternion rotation = Quaternion.LookRotation(toPlayer);

        domainCenter   = position;
        domainForward  = forward;
        domainArenaRot = rotation;

        // The guard stands out in the ring, facing the middle where you
        // will be standing.
        domainGuardPos = position + forward * DomainGuardRadius;
        domainGuardPos.y = position.y;
        domainGuardRot = Quaternion.LookRotation(position - domainGuardPos);

        domainArenaId = GTConsole.GetFreeAssetID();
        domainHornsId = GTConsole.GetFreeAssetID();
        domainSwordId = GTConsole.GetFreeAssetID();
        domainGuardId = GTConsole.GetFreeAssetID();

        domainEpoch++;
        int epoch = domainEpoch;

        // Spawn first; every command after it waits for the asset to
        // exist (Console gives each one up to ten seconds).
        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, DomainBundle, DomainArenaAsset,
                domainArenaId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, domainArenaId);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, domainArenaId, position);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, domainArenaId, rotation);

        NotifiLib.SendNotification("Demon Domain open.");

        CoroutineManager.Instance.StartCoroutine(SpawnDomainPieces(epoch));
        CoroutineManager.Instance.StartCoroutine(ResendDomain(epoch));
        CoroutineManager.Instance.StartCoroutine(DomainRigLoop(epoch));
    }

    // The arena lands first; the moment it exists you are standing in the
    // middle of it, then the horns, the sword and finally the bodyguard -
    // each piece waits for the one before it, because two spawns from one
    // bundle in flight at once get the second copy rejected.
    private static IEnumerator SpawnDomainPieces(int epoch)
    {
        int arenaId = domainArenaId;

        float giveUp = Time.time + 10f;

        while (!Alive(arenaId) && Time.time < giveUp)
            yield return null;

        if (domainEpoch != epoch)
            yield break;

        if (!Alive(arenaId))
        {
            // The bundle never arrived (host unreachable, or the file not
            // published yet). Clear the ids and flip the switch so the next
            // press is a clean retry: otherwise the allocated id makes
            // SpawnDomain return early and the button sits ON doing nothing.
            DomainCleanup();
            SetSwitchOff("Demon Domain");

            NotifiLib.SendNotification("Demon Domain failed to download - press again.");

            yield break;
        }

        // Step inside: the floor's top sits exactly on the ground point
        // the arena was planted at, so the centre is the standing spot.
        ConsoleUtils.TeleportPlayer(domainCenter);

        yield return null;
        yield return null;

        // Re-check AFTER the teleport yields: DomainCleanup or the room
        // reset landing in those two frames would otherwise re-paint
        // the rig black with no domain up, and spawn the pieces with
        // id -1 (an asset nothing can ever destroy).
        if (domainEpoch != epoch)
            yield break;

        DomainApplyRig();

        SendDomainPiece(DomainHornsAsset, domainHornsId, DomainHornsAnchor);
        yield return FitDomainPiece(domainHornsId, true);

        if (domainEpoch != epoch)
            yield break;

        SendDomainPiece(DomainSwordAsset, domainSwordId, DomainSwordAnchor);
        yield return FitDomainPiece(domainSwordId, false);

        if (domainEpoch != epoch)
            yield break;

        // The bodyguard rides the wendigo's own bundle, so it goes out
        // now the arena's bundle has settled: scaled down, standing in the
        // ring and turned to face the middle.
        int guardId = domainGuardId;

        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, DomainGuardBundle, DomainGuardAsset,
                guardId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, guardId);
        GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, guardId,
                Vector3.one * DomainGuardScale);
        GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, guardId, domainGuardPos);
        GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, guardId, domainGuardRot);

        // The bodyguard gets the same three hit points as the stalker,
        // kept at its own spawn scale for the death sequence.
        StampDemon(guardId, DomainGuardScale);
    }

    // The full spawn/anchor run for one bound piece, like SendCat: spawn,
    // colliders out, anchor, then the placeholder zero pose - anchor before
    // pose because BindObject re-parents and would carry the pose away
    // with it. FitDomainPiece lands the real pose once it exists.
    private static void SendDomainPiece(string assetName, int assetId, int anchorSlot)
    {
        // A cleaned-up domain hands over id -1: spawning that would
        // create an asset keyed -1 that nothing can ever destroy.
        if (assetId < 0)
            return;

        GTConsole.ExecuteCommand("asset-spawn", ReceiverGroup.All, DomainBundle, assetName, assetId);
        GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, assetId);
        GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, assetId, anchorSlot,
                PhotonNetwork.LocalPlayer.ActorNumber);
        GTConsole.ExecuteCommand("asset-setlocalposition", ReceiverGroup.All, assetId, Vector3.zero);
        GTConsole.ExecuteCommand("asset-setlocalrotation", ReceiverGroup.All, assetId,
                Quaternion.identity);
    }

    // Wait for one piece to exist, then place it against its anchor: the
    // horns' base rests on the crown, the sword's grip lands in the palm.
    private static IEnumerator FitDomainPiece(int assetId, bool onHead)
    {
        if (assetId < 0)
            yield break;

        float giveUp = Time.time + 15f;

        while (!Alive(assetId) && Time.time < giveUp)
            yield return null;

        if (!Alive(assetId))
            yield break;

        // Let the anchor commands land first: the pose commands below go
        // out after them and Console runs commands in order.
        yield return null;
        yield return null;

        VRRig localRig = VRRig.LocalRig;

        if (localRig == null || localRig.headMesh == null ||
            localRig.leftHandTransform == null || localRig.leftHandTransform.parent == null)
            yield break;

        Transform head = localRig.headMesh.transform;
        Transform hand = localRig.leftHandTransform.parent;

        if (onHead)
        {
            // Top of the head's own renderers, the way the hat and the
            // cats find it - anything a console asset owns is skipped, or
            // horns already parented to the crown would push their own
            // fit up by their own height.
            float headTop = head.position.y + 0.12f;

            foreach (Renderer renderer in localRig.headMesh.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer == null || UnderConsoleAsset(renderer.transform))
                    continue;

                headTop = Mathf.Max(headTop, renderer.bounds.max.y);
            }

            // The horns' pivot sits at their base, so the base lands on
            // the crown rather than hovering over it.
            FitOneCat(assetId, head,
                    new Vector3(head.position.x, headTop - 0.01f, head.position.z),
                    Quaternion.Euler(0f, head.eulerAngles.y, 0f));
        }
        else
        {
            // The sword's pivot is its grip, so the origin simply lands
            // in the palm - blade straight up, runes facing where you look.
            FitOneCat(assetId, hand, hand.position, Quaternion.Euler(0f, head.eulerAngles.y, 0f));
        }
    }

    // Anyone still downloading the bundle when the spawn burst went out
    // drops the follow-ups, so twelve seconds later the transforms and
    // anchors go out again and the fit runs once more - the cats' resend,
    // with the arena's ground point and the guard's stance in it too.
    private static IEnumerator ResendDomain(int epoch)
    {
        int arenaId = domainArenaId;
        int hornsId = domainHornsId;
        int swordId = domainSwordId;
        int guardId = domainGuardId;

        yield return new WaitForSeconds(12f);

        if (domainEpoch != epoch)
            yield break;

        if (Alive(arenaId) && domainArenaId == arenaId)
        {
            GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, arenaId, domainCenter);
            GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, arenaId, domainArenaRot);
        }

        if (Alive(hornsId) && domainHornsId == hornsId)
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, hornsId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, hornsId, DomainHornsAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
        }

        if (Alive(swordId) && domainSwordId == swordId)
        {
            GTConsole.ExecuteCommand("asset-destroycolliders", ReceiverGroup.All, swordId);
            GTConsole.ExecuteCommand("asset-setanchor", ReceiverGroup.All, swordId, DomainSwordAnchor,
                    PhotonNetwork.LocalPlayer.ActorNumber);
        }

        if (Alive(guardId) && domainGuardId == guardId)
        {
            GTConsole.ExecuteCommand("asset-setscale", ReceiverGroup.All, guardId,
                    Vector3.one * DomainGuardScale);
            GTConsole.ExecuteCommand("asset-setposition", ReceiverGroup.All, guardId, domainGuardPos);
            GTConsole.ExecuteCommand("asset-setrotation", ReceiverGroup.All, guardId, domainGuardRot);
        }

        if (domainHornsId == hornsId && Alive(hornsId))
            yield return FitDomainPiece(hornsId, true);

        if (domainSwordId == swordId && Alive(swordId))
            yield return FitDomainPiece(swordId, false);

        // The fit waits up to fifteen seconds: the domain may be gone
        // by the time it returns, and the rig must not be re-painted
        // black for a domain that no longer exists.
        if (domainEpoch != epoch)
            yield break;

        DomainApplyRig();
    }

    public static void RemoveDomain()
    {
        DomainCleanup();
    }

    // Everything the domain owns goes away: the four assets (the guard
    // only ever the one this button spawned - the standalone Wendigo
    // button keeps its own), the epochs riding on them, and your rig's
    // paint. The room leaving takes the assets with it, so ResetSwitches
    // only drops the ids and the paint and sends nothing.
    private static void DomainCleanup()
    {
        domainEpoch++;

        DestroyAsset(domainArenaId);
        DestroyAsset(domainHornsId);
        DestroyAsset(domainSwordId);
        DestroyAsset(domainGuardId);

        demonHp.Remove(domainGuardId);
        demonBaseScale.Remove(domainGuardId);
        demonDying.Remove(domainGuardId);

        domainArenaId = -1;
        domainHornsId = -1;
        domainSwordId = -1;
        domainGuardId = -1;

        DomainRestoreRig();
    }

    // ---------------------------------------------------------------------
    // The paint: your rig goes black with white, glowing eyes for as long
    // as the domain is up. The game re-syncs rig materials every so often
    // (a colour change, a cosmetic swap), so the tint is stood back up
    // every couple of seconds; whatever the game handed us in between
    // becomes the new original to restore later. Nothing a console asset
    // owns is painted - the horns and the sword ride your rig - and
    // neither is anything on a UI shader, or the menu and the name plates
    // would go black with the rest.
    // ---------------------------------------------------------------------

    private static IEnumerator DomainRigLoop(int epoch)
    {
        while (domainEpoch == epoch && PhotonNetwork.InRoom)
        {
            DomainApplyRig();
            yield return new WaitForSeconds(2f);
        }
    }

    private static void DomainApplyRig()
    {
        VRRig rig = GorillaTagger.Instance != null ? GorillaTagger.Instance.offlineVRRig : null;

        if (rig == null)
            return;

        foreach (Renderer renderer in rig.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer == null || UnderConsoleAsset(renderer.transform) ||
                IsUIRenderer(renderer))
                continue;

            Material[] current = renderer.sharedMaterials;

            if (current == null || current.Length == 0)
                continue;

            DomainRigPart part = null;

            for (int i = 0; i < domainRigParts.Count; i++)
            {
                if (domainRigParts[i].Renderer == renderer)
                {
                    part = domainRigParts[i];
                    break;
                }
            }

            if (part != null && SameMaterials(current, part.Tinted))
                continue; // still wearing our paint

            // Whatever the game is handing us now is the truth to restore
            // later; elements that are still our own copies keep the
            // older original underneath them.
            Material[] original = (Material[])current.Clone();

            if (part != null && part.Original != null && part.Original.Length == current.Length &&
                part.Tinted != null && part.Tinted.Length == current.Length)
            {
                for (int i = 0; i < current.Length; i++)
                {
                    if (current[i] != null && current[i] == part.Tinted[i])
                        original[i] = part.Original[i];
                }
            }

            Material[] tinted  = new Material[original.Length];
            bool       eyeSide = DomainIsEyeRenderer(rig, renderer);

            for (int i = 0; i < original.Length; i++)
            {
                Material source = original[i];

                if (source == null)
                {
                    tinted[i] = null;
                    continue;
                }

                string name = source.name.ToLowerInvariant();

                // "eyelash" is the one eye-named thing that stays black.
                bool eye = !name.Contains("lash") && (name.Contains("eye") || eyeSide);

                tinted[i] = DomainTint(source, eye);
            }

            renderer.sharedMaterials = tinted;

            if (part == null)
            {
                part = new DomainRigPart { Renderer = renderer, };
                domainRigParts.Add(part);
            }

            part.Original = original;
            part.Tinted   = tinted;
        }
    }

    // Eyes: a material or renderer named for them (lashes excluded), or a
    // renderer of its own under the head mesh that is barely there - the
    // way rigs that split the eyes out keep them.
    private static bool DomainIsEyeRenderer(VRRig rig, Renderer renderer)
    {
        string name = renderer.gameObject.name.ToLowerInvariant();

        if (name.Contains("lash"))
            return false;

        if (name.Contains("eye"))
            return true;

        if (rig.headMesh == null)
            return false;

        Transform head = rig.headMesh.transform;

        if (renderer.transform != head && !renderer.transform.IsChildOf(head))
            return false;

        Vector3 size = renderer.bounds.size;

        return Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < 0.07f;
    }

    private static Material DomainTint(Material source, bool eye)
    {
        Dictionary<Material, Material> cache = eye ? domainTintWhite : domainTintBlack;

        if (cache.TryGetValue(source, out Material tint) && tint != null)
            return tint;

        tint = new Material(source)
               {
                       name = source.name + (eye ? " (domain eye)" : " (domain)"),
               };

        Color color = eye ? Color.white : new Color(0.02f, 0.02f, 0.025f);

        // The rig's shaders speak one or the other; URP Lit says _BaseColor,
        // the builtin ones say _Color.
        if (tint.HasProperty("_BaseColor"))
            tint.SetColor("_BaseColor", color);

        if (tint.HasProperty("_Color"))
            tint.SetColor("_Color", color);

        // Glowing white eyes, and no leftover shine on the black body.
        if (tint.HasProperty("_EmissionColor"))
        {
            tint.SetColor("_EmissionColor", eye ? Color.white * 1.4f : Color.black);

            if (eye)
                tint.EnableKeyword("_EMISSION");
            else
                tint.DisableKeyword("_EMISSION");
        }

        cache[source] = tint;
        return tint;
    }

    // Nothing a console asset owns gets painted: the horns and the sword
    // ride your rig, and the arena would go black with the rest of it.
    private static bool UnderConsoleAsset(Transform transform)
    {
        foreach (KeyValuePair<int, GTConsole.ConsoleAsset> entry in GTConsole.ConsoleAssets)
        {
            GTConsole.ConsoleAsset asset = entry.Value;

            if (asset != null && asset.AssetObject != null &&
                transform.IsChildOf(asset.AssetObject.transform))
                return true;
        }

        return false;
    }

    // Canvas text and the menu's sprites keep their own paint - a black
    // overlay or invisible labels would be no use to anybody.
    private static bool IsUIRenderer(Renderer renderer)
    {
        if (renderer.GetComponentInParent<Canvas>() != null)
            return true;

        Material material = renderer.sharedMaterial;

        if (material == null || material.shader == null)
            return false;

        string shader = material.shader.name;

        return shader.Contains("GUI") || shader.Contains("TextMesh") || shader.Contains("Sprite") ||
               shader.Contains(" UI") || shader.StartsWith("UI/");
    }

    private static bool SameMaterials(Material[] a, Material[] b)
    {
        if (a == null || b == null || a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
                return false;
        }

        return true;
    }

    private static void DomainRestoreRig()
    {
        for (int i = 0; i < domainRigParts.Count; i++)
        {
            DomainRigPart part = domainRigParts[i];

            if (part.Renderer != null && part.Original != null)
                part.Renderer.sharedMaterials = part.Original;
        }

        domainRigParts.Clear();
    }

    // ---------------------------------------------------------------------
    // Summon: cycle the players in the room, then pull the picked one into
    // the middle of the domain with the admin-only "tp" - their client
    // teleports its own player, and nothing about their rig is touched.
    // ---------------------------------------------------------------------

    public static void SummonTargetNext(bool increment)
    {
        Photon.Realtime.Player[] others = PhotonNetwork.PlayerListOthers;

        if (others.Length == 0)
        {
            summonTargetIndex = 0;
            return;
        }

        summonTargetIndex = Next(summonTargetIndex, others.Length, increment);
    }

    public static string SummonTargetDisplay()
    {
        Photon.Realtime.Player[] others = PhotonNetwork.PlayerListOthers;

        string name = others.Length == 0
                              ? "-"
                              : others[Mathf.Clamp(summonTargetIndex, 0, others.Length - 1)].NickName;

        return $"Summon: {name}";
    }

    public static void SummonToDomain()
    {
        if (!PhotonNetwork.InRoom)
        {
            NotifiLib.SendNotification("Join a room first.");
            return;
        }

        if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId))
        {
            NotifiLib.SendNotification(
                    "<color=grey>[</color><color=red>ADMIN</color><color=grey>]</color> " +
                    "Only Console admins can summon.");

            return;
        }

        if (!Alive(domainArenaId))
        {
            NotifiLib.SendNotification("Spawn the Demon Domain first.");
            return;
        }

        Photon.Realtime.Player[] others = PhotonNetwork.PlayerListOthers;

        if (others.Length == 0)
        {
            NotifiLib.SendNotification("Nobody else is in the room.");
            return;
        }

        summonTargetIndex = ((summonTargetIndex % others.Length) + others.Length) % others.Length;

        Photon.Realtime.Player target = others[summonTargetIndex];

        // Beside you rather than on top of you: a metre and a half out
        // along the ring, still well inside the 4.5 m floor.
        Vector3    summonPos = domainCenter +
                               Vector3.Cross(Vector3.up, domainForward) * 1.5f;

        summonPos.y = domainCenter.y;

        // The receiver's own client runs TeleportPlayer on this - the
        // admin gate on "tp" is the same one every other command wears.
        GTConsole.ExecuteCommand("tp", target.ActorNumber, summonPos);

        NotifiLib.SendNotification("Summoned " + target.NickName + " into the Demon Domain.");
    }

    private static bool CanSpawn(out string reason)
    {
        if (!PhotonNetwork.InRoom)
        {
            reason = "Join a room before spawning assets.";

            return false;
        }

        // Every receiver, this client included, drops an asset command from a
        // sender it does not hold as an administrator.
        if (!HamburburData.Admins.ContainsKey(PhotonNetwork.LocalPlayer.UserId))
        {
            reason =
                    "<color=grey>[</color><color=red>ADMIN</color><color=grey>]</color> " +
                    "Only Console admins can spawn assets.";

            return false;
        }

        reason = null;

        return true;
    }
}

// Hangs on any renderer that received a runtime-built material (see
// SetFxMaterial): Unity does not free Materials when their GameObject
// dies, so without this every FX cycle leaked its materials until an
// asset purge. Destroying the object now takes the material with it.
public sealed class RiftixMaterialCleaner : MonoBehaviour
{
    private readonly List<Material> tracked = new();

    public void Track(Material material)
    {
        if (material != null && !tracked.Contains(material))
            tracked.Add(material);
    }

    private void OnDestroy()
    {
        foreach (Material material in tracked)
        {
            if (material != null)
                Destroy(material);
        }

        tracked.Clear();
    }
}
