using System;
using Keen.Game2.Client.GameSystems;
using Keen.Game2.Client.WorldObjects.Character;
using Keen.VRage.Core;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Localization;
using Keen.VRage.Library.Utils;
using Keen.VRage.Render.EngineComponents;
using Keen.VRage.Render.OutputContracts;

namespace SE2NightVision;

internal static class NightVisionHint
{
	private static readonly Guid SuitLightDefinitionGuid = new Guid("08eb981b-b072-4142-9437-5f0d1e5ad4ab");

	private const string TextKey = "SE2NightVision_NightVisionHint";

	private static readonly StringId TextId = StringId.Get("SE2NightVision_NightVisionHint");

	private static float _enableThreshold = 1.3f;

	private static float _disableThreshold = 0.15f;

	private static TimeSpan _delayEnable = TimeSpan.FromSeconds(1L);

	private static TimeSpan _delayDisable = TimeSpan.FromSeconds(13L);

	private static bool _definitionRead;

	private static volatile bool _piloting;

	private static volatile float _desiredExposure = float.NaN;

	private static RenderOutputManager? _output;

	private static bool _dark;

	private static long _candidateSinceMs = -1L;

	private static long _cooldownUntilMs;

	private static VisionMode _lastMode = VisionMode.Normal;

	private static IDisposable? _hint;

	private static string _keyName = "O";

	public static string Text => "Press " + _keyName + " to activate night vision";

	public static void SetKeyName(string keyName)
	{
		if (!(_keyName == keyName))
		{
			_keyName = keyName;
			if (_hint != null)
			{
				Hide("key changed");
			}
		}
	}

	public static void CockpitActivatePostfix()
	{
		_piloting = true;
		NightVisionPlugin.Log("[NightVision] Hint: piloting a grid");
	}

	public static void CockpitDeactivatePostfix()
	{
		_piloting = false;
		NightVisionPlugin.Log("[NightVision] Hint: left the cockpit");
	}

	public static bool GetTextPrefix(StringId __0, ref string __result)
	{
		if (__0 != TextId)
		{
			return true;
		}
		__result = Text;
		return false;
	}

	private static void OnExposureChanged(ExposureData data)
	{
		_desiredExposure = data.DesiredExposure;
	}

	public static void Tick()
	{
		if (!VisionConfig.Current.HintEnabled)
		{
			Hide("disabled");
			return;
		}
		EnsureSources();
		long tickCount = Environment.TickCount64;
		VisionMode mode = VisionModes.Mode;
		if (mode == VisionMode.Normal && _lastMode != VisionMode.Normal)
		{
			_cooldownUntilMs = tickCount + (long)(VisionConfig.Current.HintCooldownSeconds * 1000f);
		}
		_lastMode = mode;
		UpdateDarkness(tickCount);
		bool flag = _piloting && _dark && mode == VisionMode.Normal && tickCount >= _cooldownUntilMs && Sessions.Client != null;
		if (flag && _hint == null)
		{
			Show();
		}
		else if (!flag && _hint != null)
		{
			string why;
			if (_piloting)
			{
				if (mode != VisionMode.Normal)
				{
					why = "vision mode on";
				}
				else
				{
					why = ((!_dark) ? "bright" : "cooldown");
				}
			}
			else
			{
				why = "left cockpit";
			}
			Hide(why);
		}
	}

	private static void UpdateDarkness(long now)
	{
		float desiredExposure = _desiredExposure;
		if (float.IsNaN(desiredExposure))
		{
			return;
		}
		if (VisionModes.Mode != VisionMode.Normal)
		{
			_candidateSinceMs = -1L;
			return;
		}
		if (!(_dark ? (desiredExposure < _disableThreshold) : (desiredExposure > _enableThreshold)))
		{
			_candidateSinceMs = -1L;
			return;
		}
		if (_candidateSinceMs < 0)
		{
			_candidateSinceMs = now;
			return;
		}
		TimeSpan timeSpan = (_dark ? _delayDisable : _delayEnable);
		if (!((double)(now - _candidateSinceMs) < timeSpan.TotalMilliseconds))
		{
			_dark = !_dark;
			_candidateSinceMs = -1L;
			NightVisionPlugin.Log($"[NightVision] Hint: scene is now {(_dark ? "dark" : "bright")} (desired exposure {desiredExposure:0.00} EV)");
		}
	}

	private static void Show()
	{
		ContextualHintsSessionComponent contextualHintsSessionComponent = Sessions.Client?.SessionComponents.TryGet<ContextualHintsSessionComponent>();
		if (contextualHintsSessionComponent != null)
		{
			_hint = contextualHintsSessionComponent.ShowHint(LocKey.FromStringId(TextId), default);
			NightVisionPlugin.Log("[NightVision] Hint shown: \"" + Text + "\"");
		}
	}

	private static void Hide(string why)
	{
		if (_hint != null)
		{
			try
			{
				_hint.Dispose();
			}
			catch
			{
			}
			_hint = null;
			NightVisionPlugin.Log("[NightVision] Hint hidden (" + why + ")");
		}
	}

	public static void OnSessionGone()
	{
		_hint = null;
		_piloting = false;
	}

	private static void EnsureSources()
	{
		if (!_definitionRead)
		{
			_definitionRead = true;
			try
			{
				if (Singleton<DefinitionManager>.Instance.TryGetDefinition(SuitLightDefinitionGuid, out Definition definition) && definition is ToggleStatByExposureDefinition toggleStatByExposureDefinition)
				{
					_enableThreshold = toggleStatByExposureDefinition.ExposureEnableThreshold;
					_disableThreshold = toggleStatByExposureDefinition.ExposureDisableThreshold;
					_delayEnable = toggleStatByExposureDefinition.DelayBeforeEnable;
					_delayDisable = toggleStatByExposureDefinition.DelayBeforeDisable;
					NightVisionPlugin.Log($"[NightVision] Hint thresholds from suit-light definition: dark > {_enableThreshold} EV for {_delayEnable.TotalSeconds:0.#} s, bright < {_disableThreshold} EV for {_delayDisable.TotalSeconds:0.#} s");
				}
				else
				{
					NightVisionPlugin.Log("[NightVision] Hint: suit-light definition not found, using built-in thresholds (1.3 / 0.15 EV, 1 s / 13 s)");
				}
			}
			catch (Exception ex)
			{
				NightVisionPlugin.Log("[NightVision] Hint: definition read failed (" + ex.Message + "), using built-in thresholds");
			}
		}
		if (_output == null)
		{
			RenderOutputManager renderOutputManager = (Singleton<VRageCore>.Instance.Engine?.SingleOrDefault<RenderEngineComponent>())?.RenderOutputManager;
			if (renderOutputManager != null)
			{
				_output = renderOutputManager;
				renderOutputManager.OnExposureChanged += OnExposureChanged;
				NightVisionPlugin.Log("[NightVision] Hint: listening to exposure changes");
			}
		}
	}
}
