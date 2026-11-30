using BepInEx.Logging;
using HarmonyLib;
using OpenSkyPlusApi;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;

namespace OpenSkyPlus;

internal static class DeviceControls
{
    private static ManualLogSource _logger;
    private static object _launchMonitorWrapper;
    private static object _launchMonitorController;
    private static OpenSkyPlusConfiguration.Configuration _config;
    public static bool? Armed { get; private set; }
    public static Handedness? HandednessValue { get; private set; }

    internal static void ResetArmedState()
    {
        Armed = null;
    }

    public static void Initialize(ManualLogSource log)
    {
        _logger = log;
        _config = OpenSkyPlusConfiguration.Config;
    }

    public static void CheckAssemblyAndLicense()
    {
        try
        {
            var unityAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => a.GetName().Name.Equals("Assembly-CSharp"));

            if (unityAssembly == null)
            {
                // Assembly not found. Try path from configuration
                var assemblyPath = Path.Combine(_config.AppSettings.LaunchMonitorAppPath,
                    $"{_config.AppSettings.LaunchMonitor}_Data\\Managed", "Assembly-CSharp.dll");
                _logger.LogDebug($"Loading Assembly-CSharp from {assemblyPath}");
                unityAssembly = Assembly.LoadFrom(assemblyPath);
            }

            var launchMonitorAppVersion = unityAssembly
                .GetType("ECIHIAMNLCN")?
                .GetProperty("MPGEGBMCFFN", BindingFlags.Static | BindingFlags.Public)?
                .GetValue(null)?.ToString();

            if (launchMonitorAppVersion == null)
                throw new OpenSkyPlusApiException("Could not find Assembly-CSharp.dll. Check the app installation and try again.");

            _logger.LogDebug("Assembly-CSharp.dll is loaded");

            if (launchMonitorAppVersion != OpenSkyPlusApi.SupportedVersion)
            {
                _logger.LogWarning(
                    $"{_config.AppSettings.LaunchMonitor} application version does not match supported version. Application may not work correctly.");
                _logger.LogWarning($"Supported version: {OpenSkyPlusApi.SupportedVersion}");
                _logger.LogWarning($"Found: {launchMonitorAppVersion}");
            }
        }
        catch (OpenSkyPlusApiException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new OpenSkyPlusApiException(
                $"{_config.AppSettings.LaunchMonitor} assemblies not found. Check the app path and try again.", ex);
        }

        // THIS LINE CHECKS TO MAKE SURE THE LICENSE IS VALID. DO NOT DELETE THIS LINE OR THE CHECK WILL NOT WORK!
        if (!CheckLicense())
        {
            throw new OpenSkyPlusApiException(
                $"Could not verify license for {_config.AppSettings.LaunchMonitor}. This application will not work without a valid license.");
        }

        try
        {
            InitializeLaunchMonitorWrapper();
            InitializeLaunchMonitorController();
        }
        catch (Exception ex)
        {
            _logger.LogFatal($"Could not initialize {_config.AppSettings.LaunchMonitor} wrapper functions:\n{ex}");
            throw new OpenSkyPlusApiException(
                $"Failed to locate {_config.AppSettings.LaunchMonitor} monitor wrapper functions.\n" +
                $"Is this Api compatible with the version {_config.AppSettings.LaunchMonitor}?", ex);
        }

        static bool CheckLicense()
        {
            try
            {
                var licenseType = AccessTools.TypeByName(
                    $"{_config.AppSettings.LaunchMonitor}Wrapper.EONIOHDNGND+MOBEJGCNPEM");
                var licenseStatusProperty = licenseType?.GetProperty("GNFAINMEEHO");
                if (licenseStatusProperty == null)
                {
                    _logger.LogWarning("License check type or property was not found.");
                    return false;
                }

                var securityType = AccessTools.TypeByName("Security.AOMKMFBGCGG");
                var securityInstance = securityType?
                    .GetProperty("KGJFDOMIPBN", BindingFlags.Public | BindingFlags.Static)?
                    .GetValue(null);
                var securityWrapperType = AccessTools.TypeByName("Security.ELOOGCNONDM");
                var securityWrapperInstance = securityWrapperType?
                    .GetProperty("IBHCDNLENEF")?
                    .GetValue(securityInstance);
                var licenseStatusInstance = AccessTools
                    .TypeByName($"{_config.AppSettings.LaunchMonitor}Wrapper.EONIOHDNGND+IBHCDNLENEF")?
                    .GetProperty("GEDJNGPNLKO")?
                    .GetValue(securityWrapperInstance);

                if ((int?)licenseStatusProperty.GetValue(licenseStatusInstance) == 0)
                {
                    _logger.LogInfo("Play and Improve license is valid");
                    return true;
                }

                _logger.LogWarning("Play and Improve license could not be verified.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning($"Exception during license check:\n{ex}");
                return false;
            }

            return false;
        }
    }

    private static void InitializeLaunchMonitorWrapper()
    {
        _logger.LogDebug("InitializeLaunchMonitorWrapper");

        var launchMonitorWrapperType =
            AccessTools.TypeByName($"{_config.AppSettings.LaunchMonitor}Wrapper.EONIOHDNGND");
        if (launchMonitorWrapperType == null)
            throw new OpenSkyPlusApiException(
                $"Could not find {_config.AppSettings.LaunchMonitor}Wrapper.EONIOHDNGND");

        var launchMonitorWrapperProperty = launchMonitorWrapperType.GetProperty("KGJFDOMIPBN");
        _launchMonitorWrapper = launchMonitorWrapperProperty?.GetValue(null);
        if (_launchMonitorWrapper == null)
            throw new OpenSkyPlusApiException("Could not initialize the launch monitor wrapper.");

        //DumpType("_launchMonitorWrapper", _launchMonitorWrapper.GetType());
        //_logger.LogInfo($"_launchMonitorWrapper:\n{System.Text.Json.JsonSerializer.Serialize(_launchMonitorWrapper, new JsonSerializerOptions() { IncludeFields = true, WriteIndented = true })}");
    }

    private static void InitializeLaunchMonitorController()
    {
        _logger.LogDebug("InitializeLaunchMonitorController");

        var securityWrapperInitializerType = AccessTools.TypeByName("SecurityWrapperInitializer");
        if (securityWrapperInitializerType == null)
            throw new OpenSkyPlusApiException("Could not find SecurityWrapperInitializer");

        var securityWrapperInitializerProp = securityWrapperInitializerType.GetProperty("KGJFDOMIPBN");
        var securityWrapperInitializerInstance = securityWrapperInitializerProp?.GetValue(null);
        var launchMonitorControllerProperty = securityWrapperInitializerType.GetProperty("IJDFIOFEBMA");
        _launchMonitorController = launchMonitorControllerProperty?.GetValue(securityWrapperInitializerInstance);
        if (_launchMonitorController == null)
            throw new OpenSkyPlusApiException("Could not initialize the launch monitor controller.");

        //DumpType("securityWrapperInitializerInstance", securityWrapperInitializerInstance.GetType());

        //DumpType("_launchMonitorController", _launchMonitorController.GetType());

        var isLeftHandednessProperty = _launchMonitorController.GetType()
            .GetProperty("EAOIHLFKBDI", BindingFlags.NonPublic | BindingFlags.Instance);
        if (isLeftHandednessProperty == null)
            throw new OpenSkyPlusApiException("Could not find the handedness property.");

        var isLeftHandedness = isLeftHandednessProperty.GetValue(_launchMonitorController);
        HandednessValue = Convert.ToBoolean(isLeftHandedness) ? Handedness.Left : Handedness.Right;
        _logger.LogInfo($"IsHandednessLeft: {isLeftHandedness}");
    }

    private static void DumpType(string member, Type type)
    {
        var sb = new StringBuilder($"Dumping type of {member}: {type.FullDescription()}:" + Environment.NewLine);
        sb.AppendLine("Interfaces:");
        foreach (var t in type.GetInterfaces())
        {
            sb.AppendLine($"\t{t}");
            sb.AppendLine("\tProperties:");
            foreach (var property in t.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                                                     BindingFlags.Instance | BindingFlags.Static))
                sb.AppendLine(
                    $"\t\t{property.PropertyType,30} {property.Name,30} - Info: {(property.CanRead ? "Read" : "")} {(property.CanWrite ? "Write" : "")} {property.Attributes}");
            sb.AppendLine("\tFields:");
            foreach (var field in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                              BindingFlags.Static))
                sb.AppendLine(
                    $"\t\t{field.FieldType,30} {field.Name,30} - Info: {(field.IsPrivate ? "Private" : "")} {(field.IsPublic ? "Public" : "")}");
        }

        sb.AppendLine("Properties:");
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                                                    BindingFlags.Instance | BindingFlags.Static))
            sb.AppendLine(
                $"\t{property.PropertyType,30} {property.Name,30} - Info: {(property.CanRead ? "Read" : "")} {(property.CanWrite ? "Write" : "")}");
        sb.AppendLine("Methods:");
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                               BindingFlags.Static))
        {
            var parameters = method.GetParameters();
            var parameterDescriptions = string.Join
            (", ", method.GetParameters()
                .Select(x => x.ParameterType + " " + x.Name)
                .ToArray());

            sb.AppendLine(
                $"\t{method.ReturnType,30} {method.Name,30}({parameterDescriptions,50}) - Info: {(method.IsPrivate ? "Private" : "Public"),10} {(method.IsStatic ? "Static" : "Instance"),10}");
        }

        sb.AppendLine("Fields:");
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                             BindingFlags.Static))
            sb.AppendLine(
                $"\t{field.FieldType,30} {field.Name,30} - Info: {(field.IsPrivate ? "Private" : "")} {(field.IsPublic ? "Public" : "")}");
        _logger.LogInfo(sb);
    }

    public static event NotificationMonitorStatusChange MessageMonitorReady;

    public static bool ArmMonitor()
    {
        _logger.LogDebug("ArmMonitor");

        // public void MDOFGLDBEIK
        try
        {
            _launchMonitorWrapper.GetType().InvokeMember(
                "MDOFGLDBEIK", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                null, _launchMonitorWrapper, null);
            Armed = true;
            MessageMonitorReady?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to arm the launch monitor:\n{ex}");
            return false;
        }
    }

    public static event NotificationMonitorStatusChange MessageMonitorNotReady;

    public static bool DisarmMonitor()
    {
        _logger.LogDebug("DisarmMonitor");

        // public void JDIMANKGGMF
        try
        {
            _launchMonitorWrapper.GetType().InvokeMember(
                "JDIMANKGGMF", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                null, _launchMonitorWrapper, null);
            Armed = false;
            MessageMonitorNotReady?.Invoke();
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to disarm the launch monitor:\n{ex}");
            return false;
        }
    }

    public static ShotMode SetShotMode(ShotMode shotMode)
    {
        _logger.LogInfo($"Setting shot mode to {shotMode}");

        // Putting:
        // public void CBJNBOIKFIE
        //
        // Normal:
        // public void FPFBIPJNOKH
        var wasArmed = Armed == true;
        try
        {
            // Set the shot mode with a single call, with no disarm or pause/resume
            // around it, so the device actually adopts the mode.
            object result;
            switch (shotMode)
            {
                case ShotMode.Putting:
                    result = _launchMonitorWrapper.GetType().InvokeMember(
                        "CBJNBOIKFIE", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                        null, _launchMonitorWrapper, null);
                    _logger.LogInfo($"Set putting mode result: {result}");
                    return ShotMode.Putting;
                case ShotMode.Normal:
                default:
                    result = _launchMonitorWrapper.GetType().InvokeMember(
                        "FPFBIPJNOKH", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                        null, _launchMonitorWrapper, null);
                    _logger.LogInfo($"Set normal mode result: {result}");
                    return ShotMode.Normal;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Couldn't set shot mode to {shotMode}:\n{ex}");
            return shotMode;
        }
        finally
        {
            _ = RefreshConnectionAndRearm(wasArmed);
        }
    }

    private static async Task RefreshConnectionAndRearm(bool wasArmed)
    {
        try
        {
            if (_config.AppSettings.RefreshConnectionAfterModeSwitch)
                await RefreshConnection();
            if (wasArmed) ArmMonitor();
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to refresh the connection after a mode switch:\n{ex}");
        }
    }

    public static async Task RefreshConnection(bool disconnectOnly = false)
    {
        _logger.LogInfo("RefreshConnection: pause/unpause");

        if (_launchMonitorController == null)
        {
            _logger.LogWarning("Launch monitor controller is not initialized; skipping refresh.");
            return;
        }

        try
        {
            // Pause SW
            _launchMonitorController.GetType()
                .InvokeMember("JNCPBMDPIKB", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                    null, _launchMonitorController, [true]);

            // Do not call twice if only want to pause (disconnect)
            if (!disconnectOnly)
            {
                await Task.Delay(200);

                // Resume SW
                _launchMonitorController.GetType()
                    .InvokeMember("JNCPBMDPIKB", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                        null, _launchMonitorController, [false]);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to refresh the launch monitor connection:\n{ex}");
        }
    }

    internal static Handedness? GetHandedness()
    {
        _logger.LogDebug($"GetHandedness: {HandednessValue}");

        return HandednessValue;
    }

    internal static Handedness? SetHandedness(Handedness handedness)
    {
        if (HandednessValue == handedness)
        {
            _logger.LogDebug($"SetHandedness to {handedness} skipped because already in proper mode");
            return HandednessValue;
        }

        _logger.LogInfo($"SetHandedness: {handedness}");

        var wasArmed = Armed == true;
        try
        {
            if (_launchMonitorWrapper == null)
                throw new InvalidOperationException("Launch monitor wrapper is not initialized.");

            var methodInfo = _launchMonitorWrapper.GetType().GetMethod("JNPKHHIIAGD");
            if (methodInfo == null)
                throw new MissingMethodException("JNPKHHIIAGD");

            var parameters = methodInfo.GetParameters();
            if (parameters.Length == 0)
                throw new InvalidOperationException("JNPKHHIIAGD has no parameters.");

            var enumType = parameters[0].ParameterType;
            // The device enum is ordered Right, Left (with a trailing sentinel).
            var enumVals = enumType.GetEnumValues();
            if (enumVals.Length < 2)
                throw new InvalidOperationException("Handedness enum has fewer than two values.");
            var handednessValue = enumVals.GetValue(handedness == Handedness.Left ? 1 : 0);

            // Set handedness with a single native call and do not disarm around it.
            // Disarming first appeared to leave the device reporting empty shot
            // records for left-handed swings.
            var result = _launchMonitorWrapper.GetType().InvokeMember(
                "JNPKHHIIAGD", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                null, _launchMonitorWrapper, [handednessValue]);
            _logger.LogInfo($"Set handedness to {handedness} ({handednessValue}) result: {result}");

            HandednessValue = handedness;
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Couldn't set handedness to {handedness}:\n{ex}");
        }
        finally
        {
            if (wasArmed) ArmMonitor();
        }

        return HandednessValue;
    }

    internal static bool SoftResetNetwork()
    {
        _logger.LogInfo("SoftReset network");

        // public void CKLGICEOKAN
        try
        {
            _launchMonitorWrapper.GetType().InvokeMember(
                "CKLGICEOKAN", BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                null, _launchMonitorWrapper, null);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning($"Failed to soft reset the network:\n{ex}");
            return false;
        }
    }

    /// <summary>
    ///     Invokes a no-argument method on the launch monitor wrapper by its (build-specific)
    ///     obfuscated name, returning the raw result or null on any failure.
    /// </summary>
    private static object InvokeWrapperMethod(string obfuscatedName)
    {
        try
        {
            if (_launchMonitorWrapper == null) return null;
            return _launchMonitorWrapper.GetType().InvokeMember(
                obfuscatedName, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                null, _launchMonitorWrapper, null);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug($"Failed to invoke wrapper method {obfuscatedName}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     Reads read-only device identity/status (firmware, SDK, state, unit type, serial, name)
    ///     from the launch monitor wrapper. Read-only; safe to call at any time. The obfuscated method
    ///     names are specific to the supported launch monitor app build (see the reverse-engineering
    ///     notes) and mirror the pattern already used for mode/handedness:
    ///     DABKNBFHGOC -> firmware version, PHONMHLBBDF -> SDK version, CNMOAIAAFLH -> state,
    ///     EBAGGKEONCH -> unit type, KKKHPPBFPOO -> serial number, BLEFODNBMNM -> box name.
    /// </summary>
    internal static string GetDeviceInfo()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Device info:");
        sb.AppendLine($"\tFirmware version: {FormatWrapperValue(InvokeWrapperMethod("DABKNBFHGOC"))}");
        sb.AppendLine($"\tSDK version: {FormatWrapperValue(InvokeWrapperMethod("PHONMHLBBDF"))}");
        sb.AppendLine($"\tState: {FormatWrapperValue(InvokeWrapperMethod("CNMOAIAAFLH"))}");
        sb.AppendLine($"\tUnit type: {FormatWrapperValue(InvokeWrapperMethod("EBAGGKEONCH"))}");
        sb.AppendLine($"\tSerial number: {FormatWrapperValue(InvokeWrapperMethod("KKKHPPBFPOO"))}");
        sb.AppendLine($"\tBox name: {FormatWrapperValue(InvokeWrapperMethod("BLEFODNBMNM"))}");
        return sb.ToString().TrimEnd();
    }

    private static string FormatWrapperValue(object value)
    {
        var text = value?.ToString();
        return string.IsNullOrEmpty(text) ? "(unknown)" : text;
    }
}
