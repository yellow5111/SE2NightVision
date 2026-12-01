using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace SE2NightVision;

internal static class Hooks
{
	private static int _fired;

	private static bool _applyFailed;

	public static void Install(Harmony harmony)
	{
		if (VisionModes.Init())
		{
			Patch(harmony, AccessTools.Method("Keen.VRage.Render12.Core.Systems.SettingsManager:SetPostProcessSettings"), null, "StockSetPostfix");
			Patch(harmony, AccessTools.Method("Keen.VRage.Render12.Core.Systems.SettingsManager:OnBeginDraw"), "BeginDrawPrefix");
			Patch(harmony, AccessTools.Method("Keen.VRage.Render12.PostProcessStage.EyeAdaptationJob:DynamicExposure"), "DynamicExposurePrefix");
			Patch(harmony, AccessTools.Method("Keen.VRage.Render12.PostProcessStage.EyeAdaptationJob:ConstantExposure"), "ConstantExposurePrefix");
		}
		PatchType(harmony, AccessTools.Method("Keen.VRage.Render12.PostProcessStage.ToneMappingJob:DoWork"), typeof(NightVisionPass), null, "ToneMappingPostfix");
		PatchType(harmony, AccessTools.Method("Keen.VRage.Render12.PostProcessStage.HighlightJob:DoWork"), typeof(ThermalPass), "HighlightPrefix");
		PatchType(harmony, AccessTools.Method("Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers.CockpitInputHandlerComponent:Activate"), typeof(NightVisionHint), null, "CockpitActivatePostfix");
		PatchType(harmony, AccessTools.Method("Keen.Game2.Client.GameSystems.PlayerControl.PlayerInput.InputHandlers.CockpitInputHandlerComponent:Deactivate"), typeof(NightVisionHint), null, "CockpitDeactivatePostfix");
		string[] array = new string[2] { "Keen.VRage.Library.Localization.LocalizationPackage", "Keen.VRage.Library.Localization.DefaultTextSource" };
		foreach (string text in array)
		{
			PatchType(harmony, AccessTools.Method(text + ":GetText"), typeof(NightVisionHint), "GetTextPrefix");
		}
		NightVisionPlugin.Log("[NightVision] Hooks installed.");
	}

	private static void PatchType(Harmony harmony, MethodBase? target, Type owner, string? prefix = null, string? postfix = null)
	{
		if (target == null)
		{
			NightVisionPlugin.Log($"[NightVision] PATCH TARGET MISSING ({owner.Name} prefix={prefix}, postfix={postfix})");
		}
		else
		{
			harmony.Patch(target, (prefix == null) ? null : new HarmonyMethod(owner, prefix), (postfix == null) ? null : new HarmonyMethod(owner, postfix));
			NightVisionPlugin.Log("[NightVision] Patched " + target.DeclaringType?.Name + "." + target.Name);
		}
	}

	private static void FirstFire(int bit, string name)
	{
		if ((Interlocked.Or(ref _fired, bit) & bit) == 0)
		{
			NightVisionPlugin.Log("[NightVision] Hook first fire: " + name);
		}
	}

	private static void StockSetPostfix()
	{
		FirstFire(1, "SetPostProcessSettings");
		try
		{
			VisionModes.OnStockSettingsSet();
		}
		catch (Exception value)
		{
			NightVisionPlugin.Log($"[NightVision] StockSet failed: {value}");
		}
	}

	private static void BeginDrawPrefix()
	{
		FirstFire(2, "OnBeginDraw");
		Apply();
	}

	private static void DynamicExposurePrefix(object __instance)
	{
		FirstFire(4, "DynamicExposure");
		if (_applyFailed)
		{
			return;
		}
		try
		{
			VisionModes.OnDynamicExposure(__instance);
		}
		catch (Exception value)
		{
			_applyFailed = true;
			NightVisionPlugin.Log($"[NightVision] DynamicExposure hook failed, amplification disabled: {value}");
		}
	}

	private static void ConstantExposurePrefix()
	{
		FirstFire(8, "ConstantExposure");
		Apply();
	}

	private static void Apply()
	{
		if (_applyFailed)
		{
			return;
		}
		try
		{
			VisionModes.ApplyForFrame();
		}
		catch (Exception value)
		{
			_applyFailed = true;
			NightVisionPlugin.Log($"[NightVision] Apply failed, amplification disabled: {value}");
		}
	}

	private static void Patch(Harmony harmony, MethodBase? target, string? prefix = null, string? postfix = null)
	{
		if (target == null)
		{
			NightVisionPlugin.Log($"[NightVision] PATCH TARGET MISSING (prefix={prefix}, postfix={postfix})");
		}
		else
		{
			harmony.Patch(target, (prefix == null) ? null : new HarmonyMethod(typeof(Hooks), prefix), (postfix == null) ? null : new HarmonyMethod(typeof(Hooks), postfix));
			NightVisionPlugin.Log("[NightVision] Patched " + target.DeclaringType?.Name + "." + target.Name);
		}
	}
}
