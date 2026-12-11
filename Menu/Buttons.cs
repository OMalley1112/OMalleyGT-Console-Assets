using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using Photon.Pun;
using StupidTemplate.Classes;
using StupidTemplate.Mods;
using StupidTemplate.Notifications;
using static StupidTemplate.Menu.Main;
using static StupidTemplate.Menu.Settings;
using Movement = StupidTemplate.Mods.Settings.Movement;

namespace StupidTemplate.Menu;

public abstract class Buttons
{
    /*
     * Here is where all of your buttons are located.
     *
     * Move to Category:
     *   new ButtonInfo
     *   {
     *       buttonText = "Settings",
     *       method     = () => SetCategory("Settings"),
     *       mode       = ButtonMode.Action,
     *       toolTip    = "Opens the main settings page for the menu.",
     *   },
     *
     * Togglable Mod:
     *   new ButtonInfo
     *   {
     *       buttonText = "Platforms",
     *       method     = () => Mods.Movement.Platforms(),
     *       toolTip    = "Spawns platforms on your hands when pressing grip.",
     *   },
     *
     * Action:
     *   new ButtonInfo
     *   {
     *       buttonText = "Disconnect",
     *       method     = () => NetworkSystem.Instance.ReturnToSinglePlayer(),
     *       mode       = ButtonMode.Action,
     *       toolTip    = "Disconnects you from the room.",
     *   },
     *
     * Incremental:
     *   new ButtonInfo
     *   {
     *       buttonText      = "Change Fly Speed",
     *       mode            = ButtonMode.Incremental,
     *       incrementMethod = Movement.ChangeFlySpeed,
     *       displayText     = () => $"Change Fly Speed [{Movement.FlySpeedName}]",
     *       toolTip         = "Changes the speed of the fly mod.",
     *   },
     */

    private static readonly ButtonInfo[] MainButtons =
    {
            new()
            {
                    buttonText = "Settings",
                    method     = () => SetCategory("Settings"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the main settings page for the menu.",
            },

            new()
            {
                    buttonText = "Room Mods",
                    method     = () => SetCategory("Room Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the room mods tab.",
            },

            new()
            {
                    buttonText = "Movement Mods",
                    method     = () => SetCategory("Movement Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the movement mods tab.",
            },

            new()
            {
                    buttonText = "Visual Mods",
                    method     = () => SetCategory("Visual Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the visual mods tab.",
            },

            new()
            {
                    buttonText = "Fun Mods",
                    method     = () => SetCategory("Fun Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the fun mods tab.",
            },

       

            new()
            {
                    buttonText = "Safety Mods",
                    method     = () => SetCategory("Safety Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the safety mods tab.",
            },

            new()
            {
                    buttonText = "Guardian",
                    method     = () => SetCategory("Guardian"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the guardian mods tab (admin only).",
            },

            new()
            {
                    buttonText = "Halloween",
                    method     = () => SetCategory("Halloween"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the halloween mods tab.",
            },

            new()
            {
                    buttonText = "Admin",
                    method     = () => SetCategory("Admin"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the console admin tab (admin only).",
            },

            new()
            {
                    buttonText = "Console Assets",
                    method     = () => SetCategory("Console Assets"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the small Console Assets page (TikTok picture spawn).",
            },

            new()
            {
                    buttonText = "Overpower Mods",
                    method     = () => SetCategory("Overpower Mods"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the overpower mods tab (admin only).",
            },
    };

   

    private static readonly ButtonInfo[] SettingsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Menu",
                    method     = () => SetCategory("Menu Settings"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the settings for the menu.",
            },

            new()
            {
                    buttonText = "Movement",
                    method     = () => SetCategory("Movement Settings"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Opens the movement settings for the menu.",
            },
    };

    private static readonly ButtonInfo[] MenuSettingsButtons =
    {
            new()
            {
                    buttonText = "Return to Settings",
                    method     = () => SetCategory("Settings"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main settings page for the menu.",
            },

            new()
            {
                    buttonText    = "Right Hand",
                    enableMethod  = () => rightHanded = true,
                    disableMethod = () => rightHanded = false,
                    enabled       = rightHanded,
                    toolTip       = "Puts the menu on your right hand.",
            },

            new()
            {
                    buttonText    = "Notifications",
                    enableMethod  = () => disableNotifications = false,
                    disableMethod = () => disableNotifications = true,
                    enabled       = !disableNotifications,
                    toolTip       = "Toggles the notifications.",
            },

            new()
            {
                    buttonText    = "Text Gradient",
                    enableMethod  = () => textGradient = true,
                    disableMethod = () => textGradient = false,
                    enabled       = textGradient,
                    toolTip       = "Paints button titles with an animated colour gradient.",
            },

            new()
            {
                    buttonText    = "Button Pop",
                    enableMethod  = () => buttonPop = true,
                    disableMethod = () => buttonPop = false,
                    enabled       = buttonPop,
                    toolTip       = "Makes buttons squash and pop back when pressed.",
            },

            new()
            {
                    buttonText    = "Disconnect Button",
                    enableMethod  = () => disconnectButton = true,
                    disableMethod = () => disconnectButton = false,
                    enabled       = disconnectButton,
                    toolTip       = "Toggles the disconnect button.",
            },

            new()
            {
                    buttonText    = "Incremental Buttons",
                    enableMethod  = () => incrementalButtons = true,
                    disableMethod = () => incrementalButtons = false,
                    enabled       = incrementalButtons,
                    toolTip       = "Shows separate minus and plus controls for incremental settings.",
            },

            new()
            {
                    buttonText    = "Rounded Menu",
                    enableMethod  = () => roundedButtons = true,
                    disableMethod = () => roundedButtons = false,
                    enabled       = roundedButtons,
                    toolTip       = "Rounds the menu, buttons, search keyboard, and other menu objects.",
            },

            new()
            {
                    buttonText    = "Drop Menu",
                    enableMethod  = () => dropMenu = true,
                    disableMethod = () => dropMenu = false,
                    enabled       = dropMenu,
                    toolTip       = "Makes the menu open while held and drop when released.",
            },

            new()
            {
                    buttonText    = "Animated Menu",
                    enableMethod  = () => animateMenu = true,
                    disableMethod = () => animateMenu = false,
                    enabled       = animateMenu,
                    toolTip       = "Adds a simple grow and shrink animation to the menu.",
            },

            new()
            {
                    buttonText      = "Gradient Animation",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ChangeGradientAnimation,
                    displayText     = () => $"Gradient Animation [{GradientAnimationName}]",
                    toolTip         = "Changes how animated gradients move.",
            },

            new()
            {
                    buttonText    = "Rainbow Colours",
                    enableMethod  = () => SetRainbowColors(true),
                    disableMethod = () => SetRainbowColors(false),
                    enabled       = rainbowColors,
                    toolTip       = "Uses animated rainbow colours instead of the selected colour scheme.",
            },

            new()
            {
                    buttonText      = "Colour Scheme",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ChangeTheme,
                    displayText     = () => $"Colour Scheme [{ThemeName}]",
                    toolTip         = "Changes the colour scheme used by the menu.",
            },

            new()
            {
                    buttonText    = "Outlines",
                    enableMethod  = () => outlines = true,
                    disableMethod = () => outlines = false,
                    enabled       = outlines,
                    toolTip       = "Adds outlines around the menu and its buttons.",
            },

            new()
            {
                    buttonText    = "Button Gradients",
                    enableMethod  = () => buttonGradients = true,
                    disableMethod = () => buttonGradients = false,
                    enabled       = buttonGradients,
                    toolTip       = "Toggles spatial gradients on buttons.",
            },

            new()
            {
                    buttonText    = "Vertical Gradients",
                    enableMethod  = () => verticalButtonGradients = true,
                    disableMethod = () => verticalButtonGradients = false,
                    enabled       = verticalButtonGradients,
                    toolTip       = "Changes button gradients between horizontal and vertical.",
            },

            new()
            {
                    buttonText    = "Top Page Buttons",
                    enableMethod  = () => pageButtonsAtTop = true,
                    disableMethod = () => pageButtonsAtTop = false,
                    enabled       = pageButtonsAtTop,
                    toolTip       = "Moves the page buttons into the first two normal button slots.",
            },
    };

    public static void CopyMyId()
    {
        try
        {
            if (!PhotonNetwork.InRoom || PhotonNetwork.LocalPlayer == null ||
                string.IsNullOrEmpty(PhotonNetwork.LocalPlayer.UserId))
            {
                NotifiLib.SendNotification("Join a lobby first, then press My ID again");
                return;
            }

            string id = PhotonNetwork.LocalPlayer.UserId;

            UnityEngine.GUIUtility.systemCopyBuffer = id;
            NotifiLib.SendNotification("Your ID: " + id);

            File.WriteAllText(Path.Combine(Paths.ConfigPath, "riftix.myid.txt"), id);
        }
        catch (Exception e)
        {
            NotifiLib.SendNotification("Could not get ID: " + e.Message);
        }
    }

    private static readonly ButtonInfo[] MovementSettingsButtons =
    {
            new()
            {
                    buttonText = "Return to Settings",
                    method     = () => SetCategory("Settings"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main settings page for the menu.",
            },

            new()
            {
                    buttonText      = "Change Fly Speed",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = Movement.ChangeFlySpeed,
                    displayText     = () => $"Change Fly Speed [{Movement.FlySpeedName}]",
                    toolTip         = "Changes the speed of the fly mod.",
            },
    };

    private static readonly ButtonInfo[] RoomModsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Disconnect",
                    method     = () => NetworkSystem.Instance.ReturnToSinglePlayer(),
                    mode       = ButtonMode.Action,
                    toolTip    = "Disconnects you from the room.",
            },
    };

    private static readonly ButtonInfo[] MovementModsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Platforms",
                    method     = Mods.Movement.Platforms,
                    toolTip    = "Spawns platforms on your hands when pressing grip.",
            },

            new()
            {
                    buttonText = "Fly",
                    method     = Mods.Movement.Fly,
                    toolTip    = "Sends you forward when holding A.",
            },

            new()
            {
                    buttonText = "Speed Boost",
                    method     = Mods.Movement.SpeedBoost,
                    toolTip    = "Increases your jump speed for a big movement speed boost.",
            },

            new()
            {
                    buttonText    = "Long Arms",
                    method        = Mods.Movement.LongArms,
                    disableMethod = Mods.Movement.UnLongArms,
                    toolTip       = "Makes your arms 15% longer, letting you reach further.",
            },

            new()
            {
                    buttonText = "Amplified Monke",
                    method     = Mods.Movement.AmplifiedMonke,
                    toolTip    = "Pushes you forward in the direction you are moving on the ground.",
            },

            new()
            {
                    buttonText = "Ground Helper",
                    method     = Mods.Movement.GroundHelper,
                    toolTip    = "Hold grip to stick to the ground and keep your speed, hold A to boost forward.",
            },

            new()
            {
                    buttonText = "Joystick Fly",
                    method     = Mods.Movement.JoystickFly,
                    toolTip    = "Fly with the joysticks, left joystick moves, right joystick goes up.",
            },

            new()
            {
                    buttonText = "WASD Fly",
                    method     = Mods.Movement.WasdFly,
                    toolTip    = "Desktop fly with WASD, Space up, Shift fast, mouse right looks and left aims your hand.",
            },

            new()
            {
                    buttonText    = "Noclip",
                    method        = Mods.Movement.Noclip,
                    disableMethod = Mods.Movement.DisableNoclip,
                    toolTip       = "Walk through walls and terrain while enabled.",
            },

            new()
            {
                    buttonText = "Dash",
                    method     = Mods.Movement.Dash,
                    toolTip    = "Press A to jump up, hold grip and push forward to dash.",
            },

            new()
            {
                    buttonText    = "Web Slingers",
                    method        = Mods.Movement.WebSlingers,
                    disableMethod = Mods.Movement.DisableWebSlingers,
                    toolTip       = "Hold grip to shoot web lines at surfaces and swing like Spider-Man.",
            },

            new()
            {
                    buttonText = "Hand Turn",
                    method     = Mods.Movement.HandTurn,
                    toolTip    = "Hold grip and point your hand down at the ground to spin your character.",
            },

            new()
            {
                    buttonText = "Tag All",
                    method     = Mods.Movement.TagAll,
                    toolTip    = "Chases and tags every untagged player in the room.",
            },

            new()
            {
                    buttonText = "Tag Gun",
                    method     = Mods.Movement.TagGun,
                    toolTip    = "Points at a player and presses trigger to tag them.",
            },

            new()
            {
                    buttonText    = "DabUp",
                    method        = Mods.DabUp.Tick,
                    disableMethod = Mods.DabUp.Disable,
                    toolTip       = "Touch a hand and press grip to dap up.",
            },
    };

    private static readonly ButtonInfo[] VisualModsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Metersfromtheplayer",
                    method     = Visual.Metersfromtheplayer,
                    disableMethod = Visual.DisableMetersfromtheplayer,
                    toolTip    = "Shows how far away other players are from you.",
             },

            new()
            {
                    buttonText    = "Box ESP",
                    method        = Visual.BoxESP,
                    disableMethod = Visual.CleanupBoxEsp,
                    toolTip       = "Draws a coloured box on every player, red means they are it.",
            },

            new()
            {
                    buttonText    = "Skeleton ESP",
                    method        = Visual.SkeletonESP,
                    disableMethod = Visual.DisableSkeletonESP,
                    toolTip       = "Draws spheres on every player's head and hands, red means they are it.",
            },

            new()
            {
                    buttonText    = "Nametags",
                    method        = Visual.Nametags,
                    disableMethod = Visual.DisableNametags,
                    toolTip       = "Gemstone-style tags above every body: ID, name, FPS, Steam and Owner tags.",
            },

            new()
            {
                    buttonText    = "Fullbright",
                    method        = Visual.Fullbright,
                    disableMethod = Visual.FullbrightOff,
                    toolTip       = "Removes fog and lights up the whole map.",
            },

            new()
            {
                    buttonText    = "Tracers",
                    method        = Visual.Tracers,
                    disableMethod = Visual.DisableTracers,
                    toolTip       = "Draws lines from your head to every player, red means they are it.",
            },
    };

    private static readonly ButtonInfo[] FunModsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page.",
            },

            new()
            {
                    buttonText    = "Rainbow Trail",
                    method        = Fun.RainbowTrail,
                    disableMethod = Fun.DisableRainbowTrail,
                    toolTip       = "A rainbow ribbon and sparkle trail that follows your head.",
            },

            new()
            {
                    buttonText    = "Finger Painter",
                    method        = Fun.FingerPainter,
                    disableMethod = Fun.DisableFingerPainter,
                    toolTip       = "Paints a coloured streak out of both of your fingertips.",
            },

            new()
            {
                    buttonText    = "Confetti Hands",
                    method        = Fun.ConfettiHands,
                    disableMethod = Fun.DisableConfettiHands,
                    toolTip       = "Both hands spray confetti wherever you move them.",
            },

            new()
            {
                    buttonText    = "Confetti Aura",
                    method        = Fun.ConfettiAura,
                    disableMethod = Fun.DisableConfettiAura,
                    toolTip       = "A soft cloud of confetti drifting up around your head.",
            },

            new()
            {
                    buttonText    = "Sparkle Feet",
                    method        = Fun.SparkleFeet,
                    disableMethod = Fun.DisableSparkleFeet,
                    toolTip       = "Leaves a trail of sparkles under your feet as you walk.",
            },

            new()
            {
                    buttonText    = "Orbiting Sparks",
                    method        = Fun.OrbitingSparks,
                    disableMethod = Fun.DisableOrbitingSparks,
                    toolTip       = "Sparks that circle your head on a wobbling ring.",
            },

            new()
            {
                    buttonText    = "Disco Head Light",
                    method        = Fun.DiscoHeadLight,
                    disableMethod = Fun.DisableDiscoHeadLight,
                    toolTip       = "A colour cycling point light that follows your head.",
            },

            new()
            {
                    buttonText    = "Zoom Lens",
                    method        = Fun.ZoomLens,
                    disableMethod = Fun.DisableZoomLens,
                    toolTip       = "Slowly zooms your camera in like a camcorder.",
            },

            new()
            {
                    buttonText    = "Fireworks",
                    method        = Fun.Fireworks,
                    disableMethod = Fun.DisableFireworks,
                    toolTip       = "Rainbow fireworks bursting in the air in front of you.",
            },

            new()
            {
                    buttonText    = "Confetti Cannon",
                    method        = Fun.ConfettiCannon,
                    disableMethod = Fun.DisableConfettiCannon,
                    toolTip       = "Fires a cone of confetti out of your right hand.",
            },

            new()
            {
                    buttonText    = "Snow Shower",
                    method        = Fun.SnowShower,
                    disableMethod = Fun.DisableSnowShower,
                    toolTip       = "A private snowfall that follows you around.",
            },

            new()
            {
                    buttonText    = "Camera Flash",
                    method        = Fun.CameraFlash,
                    disableMethod = Fun.DisableCameraFlash,
                    toolTip       = "Every few seconds your camera pops a bright flash.",
            },

            new()
            {
                    buttonText    = "Applause",
                    method        = Fun.Applause,
                    disableMethod = Fun.DisableApplause,
                    toolTip       = "Claps for you now and then with haptics and a burst of confetti.",
            },

            new()
            {
                    buttonText      = "Change Trail Width",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = Fun.ChangeTrailWidth,
                    displayText     = () => $"Change Trail Width [{Fun.TrailWidthName}]",
                    toolTip         = "Sets how thick the rainbow and finger painter trails draw.",
            },
    };

    private static readonly ButtonInfo[] SafetyModsButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Anti Report",
                    method     = Safety.AntiReportDisconnect,
                    toolTip    = "Disconnects you when someone tries to report you.",
            },
    };

    private static readonly ButtonInfo[] GuardianButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Guardian Self",
                    method     = Guardian.GuardianSelf,
                    mode       = ButtonMode.Action,
                    toolTip    = "Makes you the guardian of the room, taps the guardian idol for you if you aren't master client.",
            },

            new()
            {
                    buttonText = "Guardian All",
                    method     = Guardian.GuardianAll,
                    mode       = ButtonMode.Action,
                    toolTip    = "Turns every player into a guardian (master client only).",
            },

            new()
            {
                    buttonText = "Disable Guardian All",
                    method     = Guardian.DisableGuardianAll,
                    mode       = ButtonMode.Action,
                    toolTip    = "Removes the guardian role from every guardian zone.",
            },

            new()
            {
                    buttonText = "Grab All",
                    method     = Guardian.GuardianGrabAll,
                    toolTip    = "Hold grip to grab everyone, release to drop them (console fallback).",
            },

            new()
            {
                    buttonText = "Fling All",
                    method     = Guardian.GuardianFlingAll,
                    toolTip    = "Hold grip to fling everyone away (console fallback).",
            },

            new()
            {
                    buttonText = "Spaz All",
                    method     = Guardian.GuardianSpazAll,
                    toolTip    = "Hold grip to launch everyone in random directions (console fallback).",
            },

            new()
            {
                    buttonText = "Break Movement All",
                    method     = Guardian.GuardianBreakMovementAll,
                    toolTip    = "Hold grip to slam everyone into the ground (console fallback).",
            },

            new()
            {
                    buttonText = "Guardian Gun",
                    method     = Guardian.GuardianGun,
                    toolTip    = "Points at a player and presses trigger to make them guardian.",
            },

            new()
            {
                    buttonText = "Unguardian Gun",
                    method     = Guardian.UnguardianGun,
                    toolTip    = "Points at a guardian and presses trigger to remove their guardian role.",
            },

            new()
            {
                    buttonText = "Fling Gun",
                    method     = Guardian.GuardianFlingGun,
                    toolTip    = "Points at a player and presses trigger to launch them with your hand velocity.",
            },

            new()
            {
                    buttonText = "Break Movement Gun",
                    method     = Guardian.GuardianBreakMovementGun,
                    toolTip    = "Points at a player and presses trigger to slam them into the ground.",
            },
    };

    private static readonly ButtonInfo[] HalloweenButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Spawn Lucy",
                    method     = Halloween.SpawnLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Summons the halloween ghost (master client only).",
            },

            new()
            {
                    buttonText = "Spawn Red Lucy",
                    method     = Halloween.SpawnRedLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Summons the red halloween ghost (master client only).",
            },

            new()
            {
                    buttonText = "Spawn Blue Lucy",
                    method     = Halloween.SpawnBlueLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Summons the blue halloween ghost (master client only).",
            },

            new()
            {
                    buttonText = "Spawn Yellow Lucy",
                    method     = Halloween.SpawnYellowLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Summons the yellow halloween ghost (master client only).",
            },

            new()
            {
                    buttonText = "Lucy Grab All",
                    method     = Halloween.LucyGrabAll,
                    mode       = ButtonMode.Action,
                    toolTip    = "Makes the ghost grab everyone at once (master client only).",
            },

            new()
            {
                    buttonText = "Slow Lucy",
                    method     = Halloween.SlowLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Slows the halloween ghost down.",
            },

            new()
            {
                    buttonText = "Fast Lucy",
                    method     = Halloween.FastLucy,
                    mode       = ButtonMode.Action,
                    toolTip    = "Speeds the halloween ghost up.",
            },

            new()
            {
                    buttonText = "Reset Lucy Speed",
                    method     = Halloween.ResetLucySpeed,
                    mode       = ButtonMode.Action,
                    toolTip    = "Resets the halloween ghost back to its normal speed.",
            },

            new()
            {
                    buttonText = "Move Lucy Gun",
                    method     = Halloween.MoveLucyGun,
                    toolTip    = "Press trigger to move the halloween ghost to your pointer.",
            },

            new()
            {
                    buttonText = "Lucy Chase Gun",
                    method     = Halloween.LucyChaseGun,
                    toolTip    = "Points at a player and presses trigger to make the ghost chase them.",
            },

            new()
            {
                    buttonText = "Lucy Grab Gun",
                    method     = Halloween.LucyGrabGun,
                    toolTip    = "Points at a player and presses trigger to make the ghost grab them.",
            },

            new()
            {
                    buttonText = "Enable Terraformer",
                    method     = Halloween.EnableTerraformer,
                    mode       = ButtonMode.Action,
                    toolTip    = "Enables the halloween terraformer object.",
            },

            new()
            {
                    buttonText = "Disable Terraformer",
                    method     = Halloween.DisableTerraformer,
                    mode       = ButtonMode.Action,
                    toolTip    = "Disables the halloween terraformer object.",
            },

            new()
            {
                    buttonText = "Fast Broomsticks",
                    method     = Halloween.FastBroomsticks,
                    mode       = ButtonMode.Action,
                    toolTip    = "Makes broomstick rides finish much faster.",
            },

            new()
            {
                    buttonText = "Slow Broomsticks",
                    method     = Halloween.SlowBroomsticks,
                    mode       = ButtonMode.Action,
                    toolTip    = "Makes broomstick rides take much longer.",
            },

            new()
            {
                    buttonText = "Reset Broomsticks",
                    method     = Halloween.ResetBroomsticks,
                    mode       = ButtonMode.Action,
                    toolTip    = "Resets broomstick ride duration back to normal.",
            },
    };

    private static readonly ButtonInfo[] AdminButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText = "Silent Kick Gun",
                    method     = Admin.SilkickGun,
                    toolTip    = "Points at a player and presses trigger to silently kick them (console, admin only).",
            },

            new()
            {
                    buttonText = "Admin Laser",
                    method     = Admin.AdminLaser,
                    toolTip    = "Press X to shoot a laser that kicks who it points at (admin).",
            },

            new()
            {
                    buttonText = "Grab All",
                    method     = Admin.GrabAll,
                    toolTip    = "Holding grip teleports everyone to your hand (console, admin only).",
            },

            new()
            {
                    buttonText = "Bring Gun",
                    method     = Admin.BringGun,
                    toolTip    = "Points at a player and presses trigger to teleport them to your hand (console, admin only).",
            },

            new()
            {
                    buttonText = "Bring All",
                    method     = Admin.BringAll,
                    toolTip    = "Holding grip teleports every player to your hand one by one (console, admin only).",
            },

    };

    // The small Console Assets page: a picture, the Thor hammer, the Travis
    // statue, the Steam Icon and the Jurassic logo (see Menu/ConsoleAssetPages.cs for the spawns
    // themselves). The category is
    // adminOnly, so its rows and its entry button stay out of a non-admin's
    // menu entirely instead of dead-ending at the refusal toast.
    private static readonly ButtonInfo[] ConsoleAssetsButtons =
    {
            new()
            {
                    buttonText    = "TikTok Picture",
                    enableMethod  = ConsoleAssetPages.SpawnPicture,
                    disableMethod = ConsoleAssetPages.RemovePicture,
                    displayText   = ConsoleAssetPages.PictureDisplay,
                    toolTip       = "Spawns the TikTok picture and song on a screen in front of you.",
            },

            new()
            {
                    buttonText    = "Big TV",
                    enableMethod  = ConsoleAssetPages.SpawnBigTV,
                    disableMethod = ConsoleAssetPages.RemoveBigTV,
                    displayText   = ConsoleAssetPages.BigTVDisplay,
                    toolTip       = "Teleports you to Critters and stands a big TV playing a video.",
            },

            new()
            {
                    buttonText    = "Holy Picture",
                    enableMethod  = ConsoleAssetPages.SpawnHolyPicture,
                    disableMethod = ConsoleAssetPages.RemoveHolyPicture,
                    displayText   = ConsoleAssetPages.HolyPictureDisplay,
                    toolTip       = "Teleports you to the beach and pops a huge meme picture out of the ground.",
            },

            new()
            {
                    buttonText    = "Thor Hammer",
                    enableMethod  = ConsoleAssetPages.SpawnHammer,
                    disableMethod = ConsoleAssetPages.RemoveHammer,
                    displayText   = ConsoleAssetPages.HammerDisplay,
                    toolTip       = "Thor hammer on your left hand. Raise it up to call lightning.",
            },

            new()
            {
                    buttonText    = "Cowboy Set",
                    enableMethod  = ConsoleAssetPages.SpawnCowboy,
                    disableMethod = ConsoleAssetPages.RemoveCowboy,
                    displayText   = ConsoleAssetPages.CowboyDisplay,
                    toolTip       = "Cowboy hat on your head, Schofield on your right hand. Pull trigger to fire.",
            },

            new()
            {
                    buttonText    = "Cats",
                    enableMethod  = ConsoleAssetPages.SpawnCats,
                    disableMethod = ConsoleAssetPages.RemoveCats,
                    displayText   = ConsoleAssetPages.CatsDisplay,
                    toolTip       = "Two spinning cats, one on your hand and one on your head, with their song.",
            },

            new()
            {
                    buttonText    = "Travis",
                    enableMethod  = ConsoleAssetPages.SpawnTravis,
                    disableMethod = ConsoleAssetPages.RemoveTravis,
                    displayText   = ConsoleAssetPages.TravisDisplay,
                    toolTip       = "Spawns the Travis statue on the floor in front of you.",
            },

            new()
            {
                    buttonText    = "Steam Icon",
                    enableMethod  = ConsoleAssetPages.SpawnSteamIcon,
                    disableMethod = ConsoleAssetPages.DestroySteamIcon,
                    displayText   = ConsoleAssetPages.SteamIconDisplay,
                    toolTip       = "Spawns the glowing Steam logo on an anchor you pick.",
            },

            new()
            {
                    buttonText      = "Steam Anchor",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ConsoleAssetPages.SteamIconAnchorNext,
                    displayText     = ConsoleAssetPages.SteamAnchorDisplay,
                    toolTip         = "Where the Steam Icon sticks: Left Hand, Right Hand, or Head.",
            },

            new()
            {
                    buttonText      = "Steam Move",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ConsoleAssetPages.SteamIconMoveNext,
                    displayText     = ConsoleAssetPages.SteamMoveDisplay,
                    toolTip         = "How the Steam Icon moves: Follow you, Orbit your head, or Stay where it is.",
            },

            new()
            {
                    buttonText      = "Steam Color",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ConsoleAssetPages.SteamIconColorNext,
                    displayText     = ConsoleAssetPages.SteamColorDisplay,
                    toolTip         = "Glow colour of the Steam Icon: Blue, Rainbow, Green, Red, Gold, or Purple.",
            },

            new()
            {
                    buttonText      = "Steam Size",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ConsoleAssetPages.SteamIconSizeNext,
                    displayText     = ConsoleAssetPages.SteamSizeDisplay,
                    toolTip         = "Size of the Steam Icon: Small, Medium, Large, or XL.",
            },

            new()
            {
                    buttonText    = "Steam Sparks",
                    enableMethod  = ConsoleAssetPages.SteamIconSparksOn,
                    disableMethod = ConsoleAssetPages.SteamIconSparksOff,
                    displayText   = ConsoleAssetPages.SteamSparksDisplay,
                    toolTip       = "Extra sparks and a trail when the Steam Icon is moving fast.",
            },

            new()
            {
                    buttonText    = "Jurassic Logo",
                    enableMethod  = ConsoleAssetPages.SpawnJpLogo,
                    disableMethod = ConsoleAssetPages.RemoveJpLogo,
                    displayText   = ConsoleAssetPages.JpLogoDisplay,
                    toolTip       = "Jurassic logo floats above your left hand with its song.",
            },

            new()
            {
                    buttonText    = "King Minos",
                    enableMethod  = ConsoleAssetPages.SpawnKingMinos,
                    disableMethod = ConsoleAssetPages.RemoveKingMinos,
                    displayText   = ConsoleAssetPages.KingMinosDisplay,
                    toolTip       = "Spawns King Minos in front of you with his song and a bright finish.",
            },

            new()
            {
                    buttonText    = "Ripper",
                    enableMethod  = ConsoleAssetPages.EnableRipper,
                    disableMethod = ConsoleAssetPages.DisableRipper,
                    displayText   = ConsoleAssetPages.RipperDisplay,
                    toolTip       = "Grip near a player to grab them; grip with your other hand to tear them apart.",
            },

            new()
            {
                    buttonText    = "Dummy",
                    enableMethod  = ConsoleAssetPages.SpawnDummy,
                    disableMethod = ConsoleAssetPages.RemoveDummy,
                    displayText   = ConsoleAssetPages.DummyDisplay,
                    toolTip       = "Spawns a practice dummy (you only). Rip it apart with the Ripper; it rebuilds.",
            },

            new()
            {
                    buttonText    = "Portal Gun",
                    enableMethod  = ConsoleAssetPages.SpawnPortalGun,
                    disableMethod = ConsoleAssetPages.RemovePortalGun,
                    displayText   = ConsoleAssetPages.PortalGunDisplay,
                    toolTip       = "Rick & Morty portal gun on your left hand. Grip to open the green portal.",
            },

            new()
            {
                    buttonText    = "Scythe",
                    enableMethod  = ConsoleAssetPages.SpawnScythe,
                    disableMethod = ConsoleAssetPages.RemoveScythe,
                    displayText   = ConsoleAssetPages.ScytheDisplay,
                    toolTip       = "Scythe of the Dark Doom on your left hand. Swing it at a player to kick them.",
            },

            new()
            {
                    buttonText    = "Dark Ages Flail",
                    enableMethod  = ConsoleAssetPages.SpawnFlail,
                    disableMethod = ConsoleAssetPages.RemoveFlail,
                    displayText   = ConsoleAssetPages.FlailDisplay,
                    toolTip       = "Dark Ages flail on your RIGHT hand - the spiked ball swings on a real physics chain off the model's own bones: it lags, whips, goes taut and bounces off the floor. Swing the ball into a player: crushed flat for a beat, then flung (silkick, admin-gated like the Scythe).",
            },

            new()
            {
                    buttonText    = "Keyboard Sword",
                    enableMethod  = ConsoleAssetPages.SpawnKbSword,
                    disableMethod = ConsoleAssetPages.RemoveKbSword,
                    displayText   = ConsoleAssetPages.KbSwordDisplay,
                    toolTip       = "U MAD BRO keyboard sword on your left hand. Swing it at a player to knock them back.",
            },

            new()
            {
                    buttonText    = "DOOM SSG",
                    enableMethod  = ConsoleAssetPages.SpawnSsg,
                    disableMethod = ConsoleAssetPages.RemoveSsg,
                    displayText   = ConsoleAssetPages.SsgDisplay,
                    toolTip       = "DOOM super shotgun on your right hand. Pull the trigger: it kicks back, flashes, bangs and spits real tracers - and three shots kill a demon (they get shoved back too).",
            },

            new()
            {
                    buttonText    = "BFG 9000",
                    enableMethod  = ConsoleAssetPages.SpawnBfg,
                    disableMethod = ConsoleAssetPages.RemoveBfg,
                    displayText   = ConsoleAssetPages.BfgDisplay,
                    toolTip       = "BFG-9000 on your right hand. Pull the trigger: a slow green energy ball with a comet trail flies out and detonates on impact - zap beams fry every demon near the blast (a direct hit kills outright).",
            },

            new()
            {
                    buttonText    = "BFG 10000",
                    enableMethod  = ConsoleAssetPages.SpawnBfg10k,
                    disableMethod = ConsoleAssetPages.RemoveBfg10k,
                    displayText   = ConsoleAssetPages.Bfg10kDisplay,
                    toolTip       = "The BFG 10000 stands on the ground in front of you on its own base - seventy metres of barrel, dwarfing everything in the room, with the BASE locked in place while the gun above it turns. The right stick aims it: left/right AND up/down. Press A (or keyboard M on PC): ten seconds of swelling green charge - the floor pools green underneath and energy races along the barrel - then it fires itself - a LONG green beam slams into whatever's in front of it (walls included, it stops where it hits and bursts), plus a thick green beam locks onto every RIFTIX player in the room and follows them, doing nothing but lighting them up. (A is off the menu while it stands; B still opens it.)",
            },

            new()
            {
                    buttonText    = "DOOM Shield",
                    enableMethod  = ConsoleAssetPages.SpawnShield,
                    disableMethod = ConsoleAssetPages.RemoveShield,
                    displayText   = ConsoleAssetPages.ShieldDisplay,
                    toolTip       = "DOOM - The Dark Ages saw shield riding on your back. Left grip pulls it off into the lock: the handle latches open, your hand wraps the grip bar, and the green face points exactly where you point - let the grip go and it shoots that way (straight down, straight up, any angle), bounds off hard surfaces with spark bursts, boomerangs back and holsters itself on your back. While you hold it, the left trigger spins the blade rings and revs the real chainsaw (pressed into a wall, the spinning disc crackles sparks out of its middle).",
            },

            new()
            {
                    buttonText    = "OMALLEY",
                    enableMethod  = ConsoleAssetPages.SpawnMemorial,
                    disableMethod = ConsoleAssetPages.RemoveMemorial,
                    displayText   = ConsoleAssetPages.MemorialDisplay,
                    toolTip       = "A grave for OMALLEY: his name, your words, a cat beside it and a sad song.",
            },

            new()
            {
                    buttonText    = "3 bros",
                    enableMethod  = ConsoleAssetPages.SpawnThreeBros,
                    disableMethod = ConsoleAssetPages.RemoveThreeBros,
                    displayText   = ConsoleAssetPages.ThreeBrosDisplay,
                    toolTip       = "Cartoon cat, Slender Man and Siren Head standing together, like the video.",
            },

            new()
            {
                    buttonText    = "Mahoraga",
                    enableMethod  = ConsoleAssetPages.SpawnMahoraga,
                    disableMethod = ConsoleAssetPages.RemoveMahoraga,
                    displayText   = ConsoleAssetPages.MahoragaDisplay,
                    toolTip       = "Mahoraga stands behind you. Punch its body: the wheel on its head spins up and rings.",
            },

            new()
            {
                    buttonText    = "Tornado",
                    enableMethod  = ConsoleAssetPages.SpawnTornado,
                    disableMethod = ConsoleAssetPages.RemoveTornado,
                    displayText   = ConsoleAssetPages.TornadoDisplay,
                    toolTip       = "A fire tornado plants itself behind you, spins and slow-roams the map - and pulls you in if you get close.",
            },

            new()
            {
                    buttonText    = "2026 Peak",
                    enableMethod  = ConsoleAssetPages.SpawnPeak,
                    disableMethod = ConsoleAssetPages.RemovePeak,
                    displayText   = ConsoleAssetPages.PeakDisplay,
                    toolTip       = "A portrait screen streams the 2026 Peak song with sixteen poster cards orbiting it. Fades out slowly when you turn it off.",
            },

            new()
            {
                    buttonText    = "Wendigo",
                    enableMethod  = ConsoleAssetPages.SpawnWendigo,
                    disableMethod = ConsoleAssetPages.RemoveWendigo,
                    displayText   = ConsoleAssetPages.WendigoDisplay,
                    toolTip       = "A wendigo stands three metres in front of you, faces you and cycles idle, walk, run and chase on its own.",
            },

            new()
            {
                    buttonText    = "Doom Slayer",
                    enableMethod  = ConsoleAssetPages.SpawnDoomSlayer,
                    disableMethod = ConsoleAssetPages.RemoveDoomSlayer,
                    displayText   = ConsoleAssetPages.DoomSlayerDisplay,
                    toolTip       = "The Doom Slayer stands three metres in front of you at human size and cycles idle, walk and run. Three hit points for the DOOM SSG and the BFG 9000.",
            },

            new()
            {
                    buttonText    = "Skinwalker",
                    enableMethod  = ConsoleAssetPages.SpawnSkinwalker,
                    disableMethod = ConsoleAssetPages.RemoveSkinwalker,
                    displayText   = ConsoleAssetPages.SkinwalkerDisplay,
                    toolTip       = "The Smiley spawns nine metres behind you. It freezes when you look at it, creeps when you look away, whispers, and once it reaches you unseen it snaps to your back and copies your rig - head turns and hands rise with yours. Three hit points.",
            },

            new()
            {
                    buttonText    = "Demon Domain",
                    enableMethod  = ConsoleAssetPages.SpawnDomain,
                    disableMethod = ConsoleAssetPages.RemoveDomain,
                    displayText   = ConsoleAssetPages.DomainDisplay,
                    toolTip       = "A red-black demon arena ahead of you: spinning sigil, obsidian pillars, ember light. Steps you inside, fits devil horns on your head and a crucible in your left hand, calls a wendigo bodyguard to the ring and turns your rig black with white eyes.",
            },

            new()
            {
                    buttonText      = "Summon Target",
                    mode            = ButtonMode.Incremental,
                    incrementMethod = ConsoleAssetPages.SummonTargetNext,
                    displayText     = ConsoleAssetPages.SummonTargetDisplay,
                    toolTip         = "Who gets pulled into the Demon Domain: tap to cycle through the players in the room.",
            },

            new()
            {
                    buttonText = "Summon to Domain",
                    mode       = ButtonMode.Action,
                    method     = ConsoleAssetPages.SummonToDomain,
                    toolTip    = "Teleports the picked player into the middle of your Demon Domain - their rig is left untouched.",
            },

            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },
    };

    private static readonly ButtonInfo[] OverpowerButtons =
    {
            new()
            {
                    buttonText = "Return to Main",
                    method     = () => SetCategory("Main"),
                    mode       = ButtonMode.Action,
                    toolTip    = "Returns to the main page of the menu.",
            },

            new()
            {
                    buttonText    = "Fling Gun",
                    method        = Guardian.OverpowerFlingGun,
                    disableMethod = Guardian.PowerFlingGunOff,
                    toolTip       = "Aim at a player and hold grab to launch them hard.",
            },

            new()
            {
                    buttonText    = "Critter Spam",
                    enableMethod  = ConsoleAssetPages.CritterSpamOn,
                    disableMethod = ConsoleAssetPages.CritterSpamOff,
                    toolTip       = "Streams the little Critters map guys in front of you.",
            },

            new()
            {
                    buttonText    = "Snowball Spam",
                    enableMethod  = ConsoleAssetPages.SnowballSpamOn,
                    disableMethod = ConsoleAssetPages.SnowballSpamOff,
                    toolTip       = "Throws snowballs from both hands as fast as the game allows.",
            },
    };

    // The order here does not matter, setting categories is done by name rather than position in the array
    public static readonly ButtonCategory[] Categories =
    {
            new()
            {
                    name    = "Main",
                    buttons = MainButtons,
            },

            new()
            {
                    name    = "Settings",
                    buttons = SettingsButtons,
            },

            new()
            {
                    name    = "Menu Settings",
                    buttons = MenuSettingsButtons,
            },

            new()
            {
                    name    = "Movement Settings",
                    buttons = MovementSettingsButtons,
            },

            new()
            {
                    name    = "Room Mods",
                    buttons = RoomModsButtons,
            },

            new()
            {
                    name    = "Movement Mods",
                    buttons = MovementModsButtons,
            },

            new()
            {
                    name    = "Visual Mods",
                    buttons = VisualModsButtons,
            },

            new()
            {
                    name    = "Fun Mods",
                    buttons = FunModsButtons,
            },

            new()
            {
                    name      = "Safety Mods",
                    buttons   = SafetyModsButtons,
            },

            new()
            {
                    name      = "Guardian",
                    buttons   = GuardianButtons,
            },

            new()
            {
                    name      = "Halloween",
                    buttons   = HalloweenButtons,
            },

          

            new()
            {
                    name      = "Admin",
                    adminOnly = true,
                    buttons   = AdminButtons,
            },

            new()
            {
                    name      = "Console Assets",
                    adminOnly = true,
                    buttons   = ConsoleAssetsButtons,
            },

            new()
            {
                    name      = "Overpower Mods",
                    adminOnly = true,
                    buttons   = OverpowerButtons,
            },
    };

    private static readonly Dictionary<string, ButtonCategory> CategoryLookup = BuildCategoryLookup();
    private static readonly Dictionary<string, ButtonInfo>     ButtonLookup   = BuildButtonLookup();
    
    private static readonly Dictionary<string, ButtonInfo> SavedToggleButtonLookup =
                    BuildSavedToggleButtonLookup();

    public static IReadOnlyDictionary<string, ButtonInfo> SavedToggleButtons =>
                    SavedToggleButtonLookup;

    public static ButtonInfo[] AllButtons { get; } = BuildButtonArray();

    public static ButtonCategory GetCategory(string categoryName)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
            return null;

        CategoryLookup.TryGetValue(categoryName, out ButtonCategory category);

        return category;
    }

    public static ButtonInfo GetIndex(string buttonText)
    {
        if (string.IsNullOrWhiteSpace(buttonText))
            return null;

        ButtonLookup.TryGetValue(buttonText, out ButtonInfo button);

        return button;
    }

    private static Dictionary<string, ButtonCategory> BuildCategoryLookup()
    {
        Dictionary<string, ButtonCategory> lookup = new(StringComparer.OrdinalIgnoreCase);

        foreach (ButtonCategory category in Categories)
        {
            if (string.IsNullOrWhiteSpace(category.name))
                throw new InvalidOperationException("A button category does not have a name.");

            if (!lookup.TryAdd(category.name, category))
                throw new InvalidOperationException($"Duplicate button category named {category.name}.");

        }

        return lookup;
    }

    private static Dictionary<string, ButtonInfo> BuildButtonLookup()
    {
        Dictionary<string, ButtonInfo> lookup = new(StringComparer.OrdinalIgnoreCase);

        foreach (ButtonCategory category in Categories)
        {
            foreach (ButtonInfo button in category.buttons)
            {
                if (string.IsNullOrWhiteSpace(button.buttonText))
                    continue;

                // Duplicate names such as "Return to Main" are allowed.
                // Actual menu presses reference their ButtonInfo directly,
                // so this lookup is only used when something explicitly requests a button by name.
                lookup.TryAdd(button.buttonText, button);
            }
        }

        return lookup;
    }

    private static ButtonInfo[] BuildButtonArray()
    {
        int buttonCount = Categories.Sum(category => category.buttons.Length);

        ButtonInfo[] result = new ButtonInfo[buttonCount];

        int index = 0;

        foreach (ButtonCategory category in Categories)
        {
            foreach (ButtonInfo button in category.buttons)
            {
                result[index] = button;
                index++;
            }
        }

        return result;
    }
    
    private static Dictionary<string, ButtonInfo> BuildSavedToggleButtonLookup()
    {
            Dictionary<string, ButtonInfo> result =
                            new(
                                            StringComparer.Ordinal);

            foreach (ButtonCategory category in Categories)
            {
                    foreach (ButtonInfo button in category.buttons)
                    {
                            if (button.mode != ButtonMode.Toggle)
                                    continue;

                            string key =
                                            category.name +
                                            "/"           +
                                            button.buttonText;

                            if (!result.TryAdd(key, button))
                            {
                                    throw new InvalidOperationException(
                                                    $"Duplicate saved toggle button key {key}.");
                            }

                    }
            }

            return result;
    }
}