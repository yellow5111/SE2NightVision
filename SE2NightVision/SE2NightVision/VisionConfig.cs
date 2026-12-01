using System;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace SE2NightVision;

internal sealed class VisionConfig
{
	public string ToggleKey = "O";

	public float ExposureBoostEV = 3f;

	public float MinEyeAdaptationLogBrightness = -12f;

	public float HistogramLogMin = -14f;

	public bool InstantOnToggle = true;

	public float BrightenSpeed = 8f;

	public float DarkenSpeed = 8f;

	public float ConstantExposureBoostEV = 4f;

	public byte PhosphorR = 90;

	public byte PhosphorG = byte.MaxValue;

	public byte PhosphorB = 80;

	public float MonoMix = 1f;

	public float MonoGamma = 1.1f;

	public float MonoGain = 1.15f;

	public float BlackLevel = 0.04f;

	public float HighlightWhiten = 0.35f;

	public float Grain = 0.08f;

	public float Vignette = 0.5f;

	public bool ShowIndicator = true;

	public bool HintEnabled = true;

	public float HintCooldownSeconds = 60f;

	public float ThermalLevel0 = 0.06f;

	public float ThermalLevel1 = 0.32f;

	public float ThermalLevel2 = 0.52f;

	public float ThermalLevel3 = 0.76f;

	public float ThermalLevel4 = 1f;

	public float ThermalColdDetail = 0.22f;

	public float ThermalHotDetail = 0.15f;

	public float ThermalGlow = 0.45f;

	public float ThermalGlowRadius = 10f;

	public float ThermalNoise = 0.04f;

	public int ThermalCharacterLevel = 2;

	public float ThermalScanInterval = 0.25f;

	public float ThermalTransitionSeconds = 2f;

	public float ThermalAnimationRate = 15f;

	public float ThermalDepthTolerance = 0.02f;

	public static volatile VisionConfig Current = new VisionConfig();

	private static DateTime _lastWrite;

	private static string FilePath => Path.Combine(Path.GetDirectoryName(typeof(VisionConfig).Assembly.Location) ?? ".", "NightVision.cfg");

	public static bool Poll()
	{
		try
		{
			string filePath = FilePath;
			if (!File.Exists(filePath))
			{
				File.WriteAllText(filePath, new VisionConfig().Serialize());
				NightVisionPlugin.Log("[NightVision] Wrote default config: " + filePath);
			}
			DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(filePath);
			if (lastWriteTimeUtc == _lastWrite)
			{
				return false;
			}
			_lastWrite = lastWriteTimeUtc;
			Current = Parse(File.ReadAllLines(filePath));
			NightVisionPlugin.Log("[NightVision] Config loaded: " + Current.Summary());
			return true;
		}
		catch (Exception ex)
		{
			NightVisionPlugin.Log("[NightVision] Config error (keeping previous values): " + ex.Message);
			return false;
		}
	}

	private static VisionConfig Parse(string[] lines)
	{
		VisionConfig visionConfig = new VisionConfig();
		for (int i = 0; i < lines.Length; i++)
		{
			string text = lines[i].Split('#')[0].Trim();
			int num = text.IndexOf('=');
			if (num > 0)
			{
				string text2 = text.Substring(0, num).Trim();
				string text3 = text.Substring(num + 1).Trim();
				FieldInfo field = typeof(VisionConfig).GetField(text2);
				if (field == null || field.IsStatic)
				{
					NightVisionPlugin.Log("[NightVision] Config: unknown key '" + text2 + "'");
					continue;
				}
				object value;
				if (field.FieldType == typeof(string))
				{
					value = text3;
				}
				else
				{
					value = ((field.FieldType == typeof(bool)) ? ((object)bool.Parse(text3)) : Convert.ChangeType(text3, field.FieldType, CultureInfo.InvariantCulture));
				}
				field.SetValue(visionConfig, value);
			}
		}
		return visionConfig;
	}

	private string Serialize()
	{
		return string.Join(Environment.NewLine, new string[68]
		{
			"# SE2 Night Vision prototype - edit while the game runs, saved changes apply within a second.",
			"",
			"# Toggle key (KeyboardInputs name, e.g. N, Home, F7). Takes effect immediately.",
			"ToggleKey = " + ToggleKey,
			"",
			"# --- Light amplification ---",
			"# Flat brightness boost in EV. +1 = twice as bright. Also brightens daylight (blinding, like real NV).",
			"ExposureBoostEV = " + F(ExposureBoostEV),
			"# Floor of eye adaptation, log2 (stock -5.5). Lower = more gain in very dark scenes.",
			"MinEyeAdaptationLogBrightness = " + F(MinEyeAdaptationLogBrightness),
			"# Darkest luminance the exposure meter can see, log2 (stock -6). Keep it below the floor.",
			"HistogramLogMin = " + F(HistogramLogMin),
			"# Jump straight to the new brightness when toggling (True) instead of fading.",
			$"InstantOnToggle = {InstantOnToggle}",
			"# Adaptation speed while on (stock 0.5 brighten / 2 darken). Half-life is 1/speed seconds.",
			"BrightenSpeed = " + F(BrightenSpeed),
			"DarkenSpeed = " + F(DarkenSpeed),
			"# Only if eye adaptation is disabled in the world: brighten by this many EV.",
			"ConstantExposureBoostEV = " + F(ConstantExposureBoostEV),
			"",
			"# --- Green monotone (shader; the HUD is not affected) ---",
			"# Phosphor colour at full brightness, 0-255.",
			$"PhosphorR = {PhosphorR}",
			$"PhosphorG = {PhosphorG}",
			$"PhosphorB = {PhosphorB}",
			"# 0..1 blend from normal colours to full monotone. 0 = no green at all.",
			"MonoMix = " + F(MonoMix),
			"# Contrast curve (1 = linear, higher = deeper shadows) and brightness gain.",
			"MonoGamma = " + F(MonoGamma),
			"MonoGain = " + F(MonoGain),
			"# 0..1: how green the blacks stay; how much highlights bleed to white.",
			"BlackLevel = " + F(BlackLevel),
			"HighlightWhiten = " + F(HighlightWhiten),
			"# 0..1: sensor grain; edge vignette.",
			"Grain = " + F(Grain),
			"Vignette = " + F(Vignette),
			$"ShowIndicator = {ShowIndicator}",
			"",
			"# --- Teaching hint ---",
			"# 'Press <key> to activate night vision' while piloting a grid in the dark (stock suit-light darkness rule).",
			$"HintEnabled = {HintEnabled}",
			"# Seconds the hint stays quiet after switching night vision off (0 = show whenever it is dark).",
			"HintCooldownSeconds = " + F(HintCooldownSeconds),
			"",
			"# --- Thermal vision (white = hot) ---",
			"# Brightness 0..1 per heat level: 0 planet/sky, 1 idle block, 2 drawing power or character,",
			"# 3 supplying power, 4 firing thruster.",
			"ThermalLevel0 = " + F(ThermalLevel0),
			"ThermalLevel1 = " + F(ThermalLevel1),
			"ThermalLevel2 = " + F(ThermalLevel2),
			"ThermalLevel3 = " + F(ThermalLevel3),
			"ThermalLevel4 = " + F(ThermalLevel4),
			"# How much scene brightness shows on cold areas / hot objects.",
			"ThermalColdDetail = " + F(ThermalColdDetail),
			"ThermalHotDetail = " + F(ThermalHotDetail),
			"# Heat bloom strength 0..1 and radius in pixels; sensor noise.",
			"ThermalGlow = " + F(ThermalGlow),
			"ThermalGlowRadius = " + F(ThermalGlowRadius),
			"ThermalNoise = " + F(ThermalNoise),
			"# Heat level of characters (0..4).",
			$"ThermalCharacterLevel = {ThermalCharacterLevel}",
			"# Seconds a block takes to heat up or cool down to a new level; updates per second while it does.",
			"ThermalTransitionSeconds = " + F(ThermalTransitionSeconds),
			"ThermalAnimationRate = " + F(ThermalAnimationRate),
			"# Seconds between heat updates; depth tolerance for hiding heat behind terrain.",
			"ThermalScanInterval = " + F(ThermalScanInterval),
			"ThermalDepthTolerance = " + F(ThermalDepthTolerance),
			""
		});
	}

	public string Summary()
	{
		return $"key={ToggleKey} boost={F(ExposureBoostEV)}EV minLog={F(MinEyeAdaptationLogBrightness)} histMin={F(HistogramLogMin)} instant={InstantOnToggle} brighten={F(BrightenSpeed)} darken={F(DarkenSpeed)} mono=({PhosphorR},{PhosphorG},{PhosphorB}) mix={F(MonoMix)} gamma={F(MonoGamma)} gain={F(MonoGain)} black={F(BlackLevel)} white={F(HighlightWhiten)} grain={F(Grain)} vignette={F(Vignette)}";
	}

	private static string F(float v)
	{
		return v.ToString(CultureInfo.InvariantCulture);
	}
}
