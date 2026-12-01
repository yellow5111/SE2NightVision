using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Keen.VRage.Render.Data;

namespace SE2NightVision;

internal static class VisionModes
{
	private static volatile VisionMode _mode = VisionMode.Normal;

	private static AccessTools.FieldRef<object, PostProcessSettings>? _postProcessRef;

	private static Func<object?>? _getSettingsManager;

	private static PostProcessSettings _stock;

	private static bool _haveStock;

	private static bool _applied;

	private static bool _loggedStock;

	private const int SnapFrameCount = 3;

	private static int _snapFrames;

	private static bool _snapDirty;

	private static long _toggledAt = -1L;

	private static long _lastExposureLog;

	private static PropertyInfo? _exposureValuesProp;

	public static VisionMode Mode => _mode;

	public static event Action<VisionMode>? Changed;

	public static void Cycle()
	{
		_mode = (VisionMode)((int)(_mode + 1) % Enum.GetValues<VisionMode>().Length);
		if (VisionConfig.Current.InstantOnToggle)
		{
			Interlocked.Exchange(ref _snapFrames, 3);
		}
		_toggledAt = Environment.TickCount64;
		NightVisionPlugin.Log($"[NightVision] Vision mode -> {_mode}");
		Changed?.Invoke(_mode);
	}

	public static bool Init()
	{
		Type type = AccessTools.TypeByName("Keen.VRage.Render12.Core.CoreSystems");
		Type type2 = AccessTools.TypeByName("Keen.VRage.Render12.Core.Systems.SettingsManager");
		FieldInfo settingsField = ((type == null) ? null : AccessTools.Field(type, "Settings"));
		if (type2 == null || settingsField == null || AccessTools.Field(type2, "_postProcess") == null)
		{
			NightVisionPlugin.Log("[NightVision] Render settings not found (CoreSystems.Settings / SettingsManager._postProcess) - light amplification disabled.");
			return false;
		}
		_postProcessRef = AccessTools.FieldRefAccess<PostProcessSettings>(type2, "_postProcess");
		_getSettingsManager = () => settingsField.GetValue(null);
		return true;
	}

	public static void OnStockSettingsSet()
	{
		object obj = _getSettingsManager?.Invoke();
		if (obj != null && _postProcessRef != null)
		{
			_stock = _postProcessRef(obj);
			_haveStock = true;
			_applied = false;
			LogStock("set by game");
		}
	}

	public static void ApplyForFrame()
	{
		object obj = _getSettingsManager?.Invoke();
		if (obj == null || _postProcessRef == null)
		{
			return;
		}
		ref PostProcessSettings reference = ref _postProcessRef(obj);
		if (!_haveStock)
		{
			_stock = reference;
			_haveStock = true;
			LogStock("first frame");
		}
		bool flag = Volatile.Read(in _snapFrames) > 0;
		if (_mode != VisionMode.Normal)
		{
			reference = Amplify(_stock, VisionConfig.Current);
			reference.InstantEyeAdaptation |= flag;
			if (!_applied)
			{
				_applied = true;
				NightVisionPlugin.Log($"[NightVision] Amplification ON (+{reference.LuminanceExposure - _stock.LuminanceExposure} EV, minLog {_stock.MinEyeAdaptationLogBrightness} -> {reference.MinEyeAdaptationLogBrightness}, histMin {_stock.HistogramLogMin} -> {reference.HistogramLogMin}, snap={flag})");
			}
		}
		else if ((_applied | flag) || _snapDirty)
		{
			reference = _stock;
			reference.InstantEyeAdaptation |= flag;
			_snapDirty = flag;
			if (_applied)
			{
				NightVisionPlugin.Log("[NightVision] Amplification OFF (stock settings restored)");
			}
			_applied = false;
		}
	}

	public static void OnDynamicExposure(object eyeAdaptationJob)
	{
		ApplyForFrame();
		if (Volatile.Read(in _snapFrames) > 0 && Interlocked.Decrement(ref _snapFrames) == 0)
		{
			NightVisionPlugin.Log("[NightVision] Snap done");
		}
		long tickCount = Environment.TickCount64;
		long num = ((_toggledAt < 0) ? long.MaxValue : (tickCount - _toggledAt));
		int num2;
		if (num < 3000)
		{
			num2 = 250;
		}
		else
		{
			num2 = ((_mode != VisionMode.Normal) ? 1000 : (-1));
		}
		if (num2 >= 0 && tickCount - _lastExposureLog >= num2)
		{
			_lastExposureLog = tickCount;
			if ((object)_exposureValuesProp == null)
			{
				_exposureValuesProp = eyeAdaptationJob.GetType().GetProperty("ExposureValues");
			}
			object obj = _exposureValuesProp?.GetValue(eyeAdaptationJob);
			if (obj != null)
			{
				Type type = obj.GetType();
				float value = (float)(type.GetField("DesiredExposure")?.GetValue(obj) ?? ((object)float.NaN));
				float value2 = (float)(type.GetField("Exposure")?.GetValue(obj) ?? ((object)float.NaN));
				NightVisionPlugin.Log($"[NightVision] Exposure t+{(double)num / 1000.0:0.00}s mode={_mode}: desired={value:0.00} EV actual={value2:0.00} EV");
			}
		}
	}

	private static PostProcessSettings Amplify(PostProcessSettings s, VisionConfig c)
	{
		s.MinEyeAdaptationLogBrightness = Math.Min(s.MinEyeAdaptationLogBrightness, c.MinEyeAdaptationLogBrightness);
		s.HistogramLogMin = Math.Min(s.HistogramLogMin, Math.Min(c.HistogramLogMin, s.MinEyeAdaptationLogBrightness - 1f));
		s.LuminanceExposure += c.ExposureBoostEV;
		s.EyeAdaptationSpeedDown = Math.Max(s.EyeAdaptationSpeedDown, c.BrightenSpeed);
		s.EyeAdaptationSpeedUp = Math.Max(s.EyeAdaptationSpeedUp, c.DarkenSpeed);
		if (!s.EyeAdaptation)
		{
			s.ConstantLuminance = Math.Max(0.0001f, s.ConstantLuminance / MathF.Pow(2f, c.ConstantExposureBoostEV));
		}
		return s;
	}

	private static void LogStock(string why)
	{
		if (!_loggedStock || !(why == "first frame"))
		{
			_loggedStock = true;
			PostProcessSettings stock = _stock;
			NightVisionPlugin.Log($"[NightVision] Stock post-process ({why}): Enable={stock.Enable} EyeAdaptation={stock.EyeAdaptation} Exposure={stock.Exposure} MinLog={stock.MinEyeAdaptationLogBrightness} MaxLog={stock.MaxEyeAdaptationLogBrightness} Hist=[{stock.HistogramLogMin},{stock.HistogramLogMax}] Filter=[{stock.HistogramFilterMin},{stock.HistogramFilterMax}] SpeedUp={stock.EyeAdaptationSpeedUp} ConstLum={stock.ConstantLuminance} LumExp={stock.LuminanceExposure} White={stock.WhitePoint}");
		}
	}
}
