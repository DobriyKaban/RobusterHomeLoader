namespace Robuster.Modding.Analysis;

public static class PatchHeuristics
{
    public static string CleanTypeName(string fullOrCleanName)
    {
        if (string.IsNullOrEmpty(fullOrCleanName)) return fullOrCleanName;
        var commaIdx = fullOrCleanName.IndexOf(',');
        if (commaIdx > 0) fullOrCleanName = fullOrCleanName[..commaIdx].Trim();
        var lastDot = fullOrCleanName.LastIndexOf('.');
        return lastDot >= 0 ? fullOrCleanName[(lastDot + 1)..] : fullOrCleanName;
    }

    public static bool IsRecognizedHookMethod(string name) =>
        name is "Prefix" or "Postfix" or "Transpiler" or "Finalizer" or "Patch" or "PatchAll"
             or "RateLimitBypass" or "SpamVerbs" or "SpamRequests" or "FloodChat"
             or "WritePostfix" or "ReadPrefix"
        || name.StartsWith("Prefix", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("Postfix", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("Postfix", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith("Prefix", StringComparison.OrdinalIgnoreCase);

    public static string DetermineHookKind(string methodName, string defaultKind)
    {
        if (defaultKind is not "Patch") return defaultKind;
        if (methodName.Contains("Prefix", StringComparison.OrdinalIgnoreCase)) return "Prefix";
        if (methodName.Contains("Postfix", StringComparison.OrdinalIgnoreCase)) return "Postfix";
        if (methodName.Contains("Transpiler", StringComparison.OrdinalIgnoreCase)) return "Transpiler";
        if (methodName.Contains("Finalizer", StringComparison.OrdinalIgnoreCase)) return "Finalizer";
        return "Patch";
    }

    public static string InferTargetType(string simpleName, string? explicitType)
    {
        if (!string.IsNullOrEmpty(explicitType) && explicitType != "Engine")
            return CleanTypeName(explicitType);

        var baseName = simpleName;
        if (baseName.EndsWith("Patch", StringComparison.OrdinalIgnoreCase)) baseName = baseName[..^5];
        else if (baseName.EndsWith("Hook", StringComparison.OrdinalIgnoreCase)) baseName = baseName[..^4];

        return baseName switch
        {
            "Clyde" or "ClydeRender" => "Clyde (Graphics)",
            "ImGuiInput" => "InputManager",
            "EyeZoom" => "ContentEyeSystem",
            "OverlayBlock" => "OverlayManager",
            "CameraShake" => "CameraManager",
            "OutlineThrottle" => "OutlineSystem",
            "NoSmoke" => "SmokeEffects",
            "DamageVisualLimit" => "DamageVisualizer",
            "RemoveEffects" => "ScreenEffects",
            "AntiScreenGrab" => "ScreenshotManager",
            "DiscordAuthBypass" => "DiscordAuth",
            "TelemetryBlocker" => "Telemetry",
            "AdminPrivilege" => "AdminPrivilege",
            "AntiAim" => "AntiAim",
            "ChatTranslation" or "ChatFlood" or "ForceSay" => "ChatSystem",
            "FriendlyFire" => "Combat (FriendlyFire)",
            "NoRecoil" => "Gun (NoRecoil)",
            "AnticheatEventBlocker" => "AnticheatEvent",
            "AnticheatLogBlocker" => "AnticheatLog",
            "AnticheatSystemBlocker" => "AnticheatSystem",
            "AssemblyHider" or "AssemblySourceHider" => "ModLoader (Assemblies)",
            "ComponentHider" => "ComponentManager",
            "CommandHider" => "ConsoleHost (Commands)",
            "CVarHider" => "ConfigurationManager (CVars)",
            "EntitySystemHider" => "EntitySystemManager",
            "HelloEvent" => "EventManager (HelloEvent)",
            "IoC" or "IoCHider" => "IoCManager",
            "ModLoader" => "ModLoader",
            "Reflection" or "Reflection2" or "ReflectionFinder" => "ReflectionManager",
            "ResourceManager" => "ResourceManager",
            "TypeBlocker" or "TypeResolutionBlocker" => "TypeResolution",
            "TypeFinder" => "TypeFinder",
            "UIWindowHider" => "UIWindowManager",
            "MsgEntityOOM" => "MsgEntity (Network)",
            "VerbSpam" => "VerbSystem",
            "VoteSpam" => "VoteManager",
            "DecompressionBomb" => "NetDecompressor",
            "NetworkExploit" or "NetworkExploits" => "NetChannel",
            _ => string.IsNullOrEmpty(baseName) ? "Engine" : baseName
        };
    }

    public static string InferTargetMethod(string methodName, string targetType, string? explicitMethod)
    {
        if (!string.IsNullOrEmpty(explicitMethod) && explicitMethod != "*")
            return explicitMethod;

        var specific = methodName switch
        {
            "AssembliesPostfix" => "GetAssemblies",
            "LoadedModulesPostfix" => "LoadedModules",
            "AvailableCommandsPostfix" => "AvailableCommands",
            "GetRegisteredCVarsPostfix" => "GetRegisteredCVars",
            "GetEntitySystemTypesPostfix" => "GetEntitySystemTypes",
            "RaiseLocalEventPrefix" => "RaiseLocalEvent",
            "RaiseLocalEventObjPrefix" => "RaiseLocalEventObj",
            "GetRegisteredTypesPostfix" => "GetRegisteredTypes",
            "FindAllTypesPostfix" => "FindAllTypes",
            "ContentFindFilesPostfix" => "ContentFindFiles",
            "RaiseNetworkEventPrefix" => "RaiseNetworkEvent",
            "ChildrenPostfix" => "GetChildren",
            "WritePostfix" => "WritePacket",
            "ReadPrefix" => "ReadPacket",
            "PrefixInterceptScreenshot" => "InterceptScreenshot",
            "PostfixRestoreOverlays" => "RestoreOverlays",
            "PrefixOnDiscordAuthRequired" => "OnDiscordAuthRequired",
            "SendBurstSnapshotPrefix" => "SendBurstSnapshot",
            "PostfixHideButtons" => "HideButtons",
            "RateLimitBypass" => "RateLimitBypass",
            "SpamVerbs" => "SpamVerbs",
            "SpamRequests" => "SpamRequests",
            "FloodChat" => "FloodChat",
            "Translate" or "ReplaceContent" => "Translate",
            _ => null
        };

        if (specific != null) return specific;

        if (methodName.StartsWith("Prefix", StringComparison.OrdinalIgnoreCase) && methodName.Length > 6)
            return methodName[6..];
        if (methodName.StartsWith("Postfix", StringComparison.OrdinalIgnoreCase) && methodName.Length > 7)
            return methodName[7..];
        if (methodName.EndsWith("Postfix", StringComparison.OrdinalIgnoreCase) && methodName.Length > 7)
            return methodName[..^7];
        if (methodName.EndsWith("Prefix", StringComparison.OrdinalIgnoreCase) && methodName.Length > 6)
            return methodName[..^6];

        if (targetType.Contains("Clyde")) return "RenderFrame";
        if (targetType.Contains("Input")) return "ProcessInput";
        if (targetType.Contains("Eye")) return "UpdateEyeZoom";
        if (targetType.Contains("Overlay")) return "DrawOverlays";
        if (targetType.Contains("Camera")) return "ApplyShake";
        if (targetType.Contains("Outline")) return "ThrottleOutline";
        if (targetType.Contains("Smoke")) return "DrawSmoke";
        if (targetType.Contains("Damage")) return "LimitDamageVisual";
        if (targetType.Contains("ScreenEffects")) return "DrawEffects";
        if (targetType.Contains("Screenshot")) return "TakeScreenshot";
        if (targetType.Contains("Discord")) return "Authenticate";
        if (targetType.Contains("Telemetry")) return "SendTelemetry";
        if (targetType.Contains("Admin")) return "CheckPrivilege";
        if (targetType.Contains("AntiAim")) return "UpdateRotation";
        if (targetType.Contains("Recoil")) return "ApplyRecoil";
        if (targetType.Contains("Combat")) return "CanDamage";
        if (targetType.Contains("Anticheat")) return "ProcessCheck";
        if (targetType.Contains("Assemblies") || targetType.Contains("ModLoader")) return "GetLoadedModules";
        if (targetType.Contains("Component")) return "GetComponentTypes";
        if (targetType.Contains("CVar")) return "GetCVars";
        if (targetType.Contains("EntitySystem")) return "GetEntitySystems";
        if (targetType.Contains("IoC")) return "Resolve";
        if (targetType.Contains("Reflection")) return "FindAllTypes";
        if (targetType.Contains("Resource")) return "FindFiles";
        if (targetType.Contains("Type")) return "ResolveType";
        if (targetType.Contains("UIWindow")) return "GetChildren";
        if (targetType.Contains("MsgEntity")) return "WriteMessage";
        if (targetType.Contains("Verb")) return "ExecuteVerb";
        if (targetType.Contains("Vote")) return "CastVote";
        if (targetType.Contains("Chat")) return "SendMessage";
        if (targetType.Contains("Decompress")) return "Decompress";

        return "Execute";
    }
}
