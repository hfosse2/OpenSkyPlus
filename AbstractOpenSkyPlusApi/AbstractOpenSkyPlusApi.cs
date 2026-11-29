using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json;

namespace OpenSkyPlusApi;

public abstract class AbstractOpenSkyPlusApi
{
    private static object _apiInstance;

    public static string ApiVersion = "1.0"; // Must match OpenSkyPlus Api version
    private Action _onConnect = () => { };
    private Action _onDisconnect = () => { };
    private Action _onNotReady = () => { };
    private Action _onReady = () => { };
    private Action _onShot = () => { };

    private readonly HashSet<string> _pendingActions = new();
    private readonly Dictionary<string, Action> _registeredActions = new();

    public string PluginName = "My Plugin";

    /// <summary>
    ///     Override with the method to call when the launch monitor is connected
    /// </summary>
    protected Action OnConnect
    {
        get => _onConnect;
        set
        {
            _onConnect = value;
            RegisterAction("_onConnect");
        }
    }

    /// <summary>
    ///     Override with the method to call when the launch monitor is disconnected
    /// </summary>
    protected Action OnDisconnect
    {
        get => _onDisconnect;
        set
        {
            _onDisconnect = value;
            RegisterAction("_onDisconnect");
        }
    }

    /// <summary>
    ///     Override with the method to call when the monitor is ready to receive a Shot
    /// </summary>
    protected Action OnReady
    {
        get => _onReady;
        set
        {
            _onReady = value;
            RegisterAction("_onReady");
        }
    }

    /// <summary>
    ///     Override with the method to call when the monitor isn't ready to read a Shot
    /// </summary>
    protected Action OnNotReady
    {
        get => _onNotReady;
        set
        {
            _onNotReady = value;
            RegisterAction("_onNotReady");
        }
    }

    /// <summary>
    ///     Override with the method to call when a Shot is received by the monitor
    /// </summary>
    protected Action OnShot
    {
        get => _onShot;
        set
        {
            _onShot = value;
            RegisterAction("_onShot");
        }
    }

    private void Init(object apiInstance)
    {
        if (apiInstance == null)
            throw new Exception("Could not find OpenSkyPlus Api.\nThis plugin is " +
                                "not meant to be run in isolation. Please see documentation.");

        _apiInstance = apiInstance;

        // Replay actions that were assigned before Init was called.
        var pending = new List<string>(_pendingActions);
        _pendingActions.Clear();
        foreach (var action in pending) RegisterAction(action);
    }

    /// <summary>
    ///     Plugin entrypoint. Override with any initialization code you need
    ///     such as establishing a connection with the simulator software.
    /// </summary>
    protected abstract void Initialize();

    /// <summary>
    ///     Gets the current connection status of the monitor
    /// </summary>
    public virtual bool IsConnected()
    {
        return (bool?)_apiInstance?.GetType()
            .GetMethod("IsConnected", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? false;
    }

    /// <summary>
    ///     Gets the current ready status of the monitor
    /// </summary>
    public virtual bool IsReady()
    {
        return (bool?)_apiInstance?.GetType()
            .GetMethod("IsReady", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? false;
    }

    /// <summary>
    ///     Takes the launch monitor out of putting mode
    /// </summary>
    public virtual bool SetNormalMode()
    {
        return (bool?)_apiInstance?.GetType()
            .GetMethod("SetNormalMode", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? false;
    }

    /// <summary>
    ///     Puts the launch monitor in putting mode
    /// </summary>
    public virtual bool SetPuttingMode()
    {
        return (bool?)_apiInstance?.GetType()
            .GetMethod("SetPuttingMode", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? false;
    }

    /// <summary>
    ///     Returns the monitor's current battery level
    /// </summary>
    public virtual int GetBatteryLevel()
    {
        throw new NotImplementedException("Battery level not yet implemented");
    }

    /// <summary>
    ///     Checks if the monitor's battery is currently Charging or not
    /// </summary>
    public virtual bool IsCharging()
    {
        throw new NotImplementedException("Charging status not yet implemented");
    }

    /// <summary>
    ///     Gets the current Shot mode
    /// </summary>
    public virtual ShotMode GetShotMode()
    {
        return (ShotMode?)_apiInstance?.GetType()
            .GetMethod("GetShotMode", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? ShotMode.Normal;
    }

    /// <summary>
    ///     Returns the last Shot received by the monitor
    /// </summary>
    public virtual ShotData GetLastShot()
    {
        try
        {
            var shot = _apiInstance?.GetType()
                .GetMethod("GetLastShot", BindingFlags.Public | BindingFlags.Instance)?
                .Invoke(_apiInstance, null);

            var jsonShot = JsonSerializer.Serialize(shot);
            return JsonSerializer.Deserialize<ShotData>(jsonShot);
        }
        catch (Exception ex)
        {
            LogToOpenSkyPlus($"Failed to get the last Shot from the Api:\n{ex}", LogLevels.Warning);
            return null;
        }
    }

    /// <summary>
    ///     Tells the launch monitor that the game is ready for the next Shot
    /// </summary>
    public virtual bool ReadyForNextShot()
    {
        return (bool?)_apiInstance?.GetType()
            .GetMethod("ReadyForNextShot", BindingFlags.Public | BindingFlags.Instance)?
            .Invoke(_apiInstance, null) ?? false;
    }

    /// <summary>
    ///     Sends a message to the OpenSkyPlus logger
    /// </summary>
    public void LogToOpenSkyPlus(string message, LogLevels level)
    {
        try
        {
            _apiInstance?.GetType()
                .GetMethod("LogToOpenSkyPlus", BindingFlags.Public | BindingFlags.Instance,
                    null, [typeof(string), typeof(object)], null)?
                .Invoke(_apiInstance, [message, level]);
        }
        catch (Exception ex)
        {
            // Logging must never throw into plugin code.
            Console.Error.WriteLine($"Logging to OpenSkyPlus failed:\n{ex}");
        }
    }

    public void RegisterAction(string action)
    {
        if (_apiInstance == null)
        {
            _pendingActions.Add(action);
            return;
        }

        try
        {
            // AbstractOpenSkyPlusApi is a shared source file that is compiled into both
            // the framework assembly and each plugin assembly, so the host instance and
            // this plugin instance derive from different System.Type objects that share a
            // name. Resolve each field against its own runtime type so that the FieldInfo
            // and the target object always come from the same type (otherwise reflection
            // throws "field is not a field on the target object").
            var hostField = FindInstanceField(_apiInstance.GetType(), action);
            var pluginField = FindInstanceField(GetType(), action);
            if (hostField == null || pluginField == null)
            {
                LogToOpenSkyPlus($"Could not find action field '{action}'", LogLevels.Warning);
                return;
            }

            var hostAction = (Action)hostField.GetValue(_apiInstance);
            var pluginAction = (Action)pluginField.GetValue(this);

            // Replace a previously registered handler rather than stacking duplicates.
            if (_registeredActions.TryGetValue(action, out var previous))
                hostAction = (Action)Delegate.Remove(hostAction, previous);

            var combinedAction = (Action)Delegate.Combine(hostAction, pluginAction);
            hostField.SetValue(_apiInstance, combinedAction);
            _registeredActions[action] = pluginAction;
        }
        catch (Exception ex)
        {
            LogToOpenSkyPlus($"Failed to register {action} Action:\n{ex}", LogLevels.Warning);
        }
    }

    /// <summary>
    ///     Finds a non-public instance field by walking the type hierarchy. Used instead of
    ///     <c>typeof(AbstractOpenSkyPlusApi).GetField(...)</c> so that plugins compiled as
    ///     separate assemblies (each carrying their own copy of this shared source file)
    ///     resolve the field on the correct runtime type.
    /// </summary>
    private static FieldInfo FindInstanceField(Type type, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var field = current.GetField(name,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;
        }

        return null;
    }

    public virtual Handedness? GetHandedness()
    {
        try
        {
            var result = _apiInstance?.GetType()
                .GetMethod("GetHandedness", BindingFlags.Public | BindingFlags.Instance)?
                .Invoke(_apiInstance, null);
            return result is Handedness handedness ? handedness : null;
        }
        catch (Exception ex)
        {
            LogToOpenSkyPlus($"Failed to get handedness:\n{ex}", LogLevels.Warning);
            return null;
        }
    }

    public virtual Handedness? SetHandedness(Handedness handedness)
    {
        try
        {
            var methodInfo = _apiInstance?.GetType()
                .GetMethod("SetHandedness", BindingFlags.Public | BindingFlags.Instance);
            if (methodInfo == null) return null;

            var parameters = methodInfo.GetParameters();
            if (parameters.Length == 0) return null;

            var enumVals = parameters[0].ParameterType.GetEnumValues();
            var index = (int)handedness;
            if (index < 0 || index >= enumVals.Length) return null;

            var result = methodInfo.Invoke(_apiInstance, [enumVals.GetValue(index)]);
            return result is Handedness newHandedness ? newHandedness : null;
        }
        catch (Exception ex)
        {
            LogToOpenSkyPlus($"Failed to set handedness:\n{ex}", LogLevels.Warning);
            return null;
        }
    }
}

public class ShotData
{
    public virtual BallPositions BallPosition { get; set; } = BallPositions.Unknown;
    public virtual ClubData Club { get; set; } = new();
    public virtual LaunchData Launch { get; set; } = new();
    public virtual SpinData Spin { get; set; } = new();
}

public class ClubData
{
    public virtual float HeadSpeed { get; set; }

    public virtual float HeadSpeedConfidence { get; set; }

    // TODO: those are calculated, WIP
    //public virtual float AngleOfAttack { get; set; }

    //public virtual float FaceToTarget { get; set; }

    //public virtual float Path { get; set; }
}

public class LaunchData
{
    public virtual float HorizontalAngle { get; set; }
    public virtual float HorizontalAngleConfidence { get; set; }
    public virtual float LaunchAngle { get; set; }
    public virtual float LaunchAngleConfidence { get; set; }
    public virtual float TotalSpeed { get; set; }
    public virtual float TotalSpeedConfidence { get; set; }
}

public class SpinData
{
    public virtual float Backspin { get; set; }
    public virtual float SideSpin { get; set; }
    public virtual float TotalSpin { get; set; }
    public virtual float SpinAxis { get; set; }
    public virtual float MeasurementConfidence { get; set; }
}

public enum ShotMode
{
    Normal,
    Putting
}

public enum BallPositions
{
    Ok = 0,
    Near = 1,
    Far = 2,
    Unknown = 3
}

public enum LogLevels
{
    Info,
    Debug,
    Warning,
    Error
}

public enum Handedness
{
    Right,
    Left
}