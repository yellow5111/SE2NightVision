using System;
using System.Collections.Generic;
using System.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render12.Core;
using Keen.VRage.Render12.Core.CommandLists;
using Keen.VRage.Render12.Core.Systems;
using Keen.VRage.Render12.GeometryStage.Passes;
using Keen.VRage.Render12.PostProcessStage;
using Keen.VRage.Render12.PrepareStage;
using Keen.VRage.Render12.Resources.BindableBuffers;
using Keen.VRage.Render12.Resources.BindableTextures;
using Keen.VRage.Render12.Resources.PipelineStates;
using Keen.VRage.Render12.Resources.RootSignature;
using Keen.VRage.Render12.Resources.Utilities;
using Keen.VRage.Render12.Resources.Views;
using Keen.VRage.Render12.SceneSystem;
using Keen.VRage.Render12.Utils;
using Vortice.DXGI;
using Vortice.Direct3D12;

namespace SE2NightVision;

internal static class ThermalPass
{
	private struct Constants
	{
		public float Level0;

		public float Level1;

		public float Level2;

		public float Level3;

		public float Level4;

		public float ColdDetail;

		public float HotDetail;

		public float Glow;

		public float GlowRadius;

		public float Noise;

		public float Time;

		public float DepthTolerance;

		public uint Width;

		public uint Height;

		public uint HasHeat;

		public uint Pad;
	}

	private static readonly ComputeShaderProgram Program = new ComputeShaderProgram("ThermalVision.hlsl", () => new Keen.VRage.Render12.Resources.RootSignature.RootParameter[5]
	{
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateCBV<Keen.VRage.Render12.Resources.Views.IConstantBufferView>(0, 0, ShaderVisibility.All),
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateUAV<Keen.VRage.Render12.Resources.Views.IRWTexture2DView>(0, 0, ShaderVisibility.All),
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateSRV<Keen.VRage.Render12.Resources.Views.ITexture2DView>(0, 0, ShaderVisibility.All, isNullable: true),
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateSRV<Keen.VRage.Render12.Resources.Views.ITexture2DView>(1, 0, ShaderVisibility.All, isNullable: true),
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateSRV<Keen.VRage.Render12.Resources.Views.ITexture2DView>(2, 0, ShaderVisibility.All)
	});

	private static readonly Stopwatch Clock = Stopwatch.StartNew();

	private static Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableRenderTargetTexture>? _heat;

	private static Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableDepthStencilTexture>? _heatDepth;

	private static bool _failed;

	private static bool _loggedHeat;

	private static bool _loggedDispatch;

	private static bool _loggedNulls;

	public static void PollSource()
	{
		Program.PollSource();
	}

	public static bool HighlightPrefix(Keen.VRage.Render12.PostProcessStage.HighlightJob __instance, Keen.VRage.Render12.Core.CommandLists.DirectCommandList commandList, ref Keen.VRage.Render12.PrepareStage.CullingContext cullingContext, Keen.VRage.Render12.Core.Systems.OutputGeometryBufferContext outputGeometryBuffers, Keen.VRage.Render12.Resources.Views.IRenderTargetView rtView)
	{
		if (VisionModes.Mode != VisionMode.Thermal)
		{
			return !ThermalHeat.HasHighlights;
		}
		if (_failed)
		{
			return false;
		}
		try
		{
			ReturnHeat();
			if (__instance._gaussianBlurColorXpsJob == null)
			{
				return false;
			}
			Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableRenderTargetTexture> value = Keen.VRage.Render12.Core.CoreSystems.BindableTexturePool.BorrowResizableRenderTargetTexture("SE2NightVision.Heat", Format.R8G8B8A8_UNorm_SRgb, Keen.VRage.Render12.Core.CoreSystems.ScreenBuffers.MaxPreUpscaleResolution);
			value.Resource.Resize(commandList, Keen.VRage.Render12.Core.CoreSystems.ScreenBuffers.PreUpscaleResolution);
			Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableDepthStencilTexture> value2 = Keen.VRage.Render12.Core.CoreSystems.BindableTexturePool.BorrowResizableDepthStencilTexture("SE2NightVision.HeatDepth", Keen.VRage.Render12.Resources.Utilities.DepthStencilFormat.HighQuality, Keen.VRage.Render12.Core.CoreSystems.ScreenBuffers.MaxPreUpscaleResolution);
			value2.Resource.Resize(commandList, Keen.VRage.Render12.Core.CoreSystems.ScreenBuffers.PreUpscaleResolution);
			commandList.ClearRenderTargetView(value.Resource);
			commandList.ClearDepthStencilView(value2.Resource.DepthStencilReadWrite, ClearFlags.Depth | ClearFlags.Stencil);
			_heat = value;
			_heatDepth = value2;
			if (Keen.VRage.Render12.Core.CoreSystems.MeshEffectSystem.HighlightCount != 0)
			{
				LogNullsOnce(__instance, cullingContext, outputGeometryBuffers, rtView, value2.Resource);
				__instance._targetViews[0] = value.Resource;
				((Keen.VRage.Render12.GeometryStage.Passes.GeometryPassJob)__instance).DrawPSOVariants(Keen.VRage.Render12.SceneSystem.PassType.Highlight, commandList, Keen.VRage.Render12.Core.CoreSystems.CommonResources.NonjitteredCameraSettings, Keen.VRage.Render12.Core.CoreSystems.CommonResources.FrameSettings, cullingContext.FirstPass, outputGeometryBuffers, rtView.Resolution, (ReadOnlySpan<Keen.VRage.Render12.Resources.Views.IRenderTargetView>)__instance._targetViews, value2.Resource.DepthStencilReadWrite, false, false, false);
				if (!_loggedHeat)
				{
					_loggedHeat = true;
					NightVisionPlugin.Log($"[NightVision] Heat buffer rendering ({Keen.VRage.Render12.Core.CoreSystems.MeshEffectSystem.HighlightCount} highlights, {value.Resource.Resolution.X}x{value.Resource.Resolution.Y}).");
				}
			}
		}
		catch (Exception value3)
		{
			_failed = true;
			ReturnHeat();
			NightVisionPlugin.Log($"[NightVision] Heat buffer failed, thermal disabled: {value3}");
		}
		return false;
	}

	private static void LogNullsOnce(Keen.VRage.Render12.PostProcessStage.HighlightJob job, Keen.VRage.Render12.PrepareStage.CullingContext? culling, Keen.VRage.Render12.Core.Systems.OutputGeometryBufferContext? buffers, Keen.VRage.Render12.Resources.Views.IRenderTargetView? rtView, Keen.VRage.Render12.Resources.BindableTextures.ResizableDepthStencilTexture? depth)
	{
		List<string> nulls;
		if (!_loggedNulls)
		{
			_loggedNulls = true;
			nulls = new List<string>();
			Check("job._targetViews", job._targetViews);
			Check("cullingContext", culling);
			Check("cullingContext.FirstPass", culling?.FirstPass);
			Check("outputGeometryBuffers", buffers);
			Check("rtView", rtView);
			Check("CoreSystems.CommonResources", Keen.VRage.Render12.Core.CoreSystems.CommonResources);
			Check("depth", depth);
			try
			{
				Check("depth.DepthStencilReadWrite", depth?.DepthStencilReadWrite);
			}
			catch (Exception ex)
			{
				nulls.Add("depth.DepthStencilReadWrite threw " + ex.GetType().Name);
			}
			try
			{
				_ = Keen.VRage.Render12.Core.CoreSystems.CommonResources?.NonjitteredCameraSettings;
			}
			catch (Exception ex2)
			{
				nulls.Add("NonjitteredCameraSettings threw " + ex2.GetType().Name + ": " + ex2.Message);
			}
			try
			{
				_ = Keen.VRage.Render12.Core.CoreSystems.CommonResources?.FrameSettings;
			}
			catch (Exception ex3)
			{
				nulls.Add("FrameSettings threw " + ex3.GetType().Name + ": " + ex3.Message);
			}
			NightVisionPlugin.Log("[NightVision] Heat pass argument check: " + ((nulls.Count == 0) ? "all non-null" : string.Join(", ", nulls)));
		}
		void Check(string name, object? value)
		{
			if (value == null)
			{
				nulls.Add(name);
			}
		}
	}

	public static void AfterToneMapping(Keen.VRage.Render12.Core.CommandLists.ComputeCommandList commandList, Keen.VRage.Render12.Resources.Views.IRWTexture2DView ldrDst)
	{
		if (VisionModes.Mode != VisionMode.Thermal || _failed)
		{
			ReturnHeat();
			return;
		}
		try
		{
			if (!Program.TryGetPso(out Keen.VRage.Render12.Resources.PipelineStates.ComputePSO pso))
			{
				ReturnHeat();
				return;
			}
			VisionConfig current = VisionConfig.Current;
			Vector2I resolution = ldrDst.Resolution;
			Constants data = new Constants
			{
				Level0 = current.ThermalLevel0,
				Level1 = current.ThermalLevel1,
				Level2 = current.ThermalLevel2,
				Level3 = current.ThermalLevel3,
				Level4 = current.ThermalLevel4,
				ColdDetail = current.ThermalColdDetail,
				HotDetail = current.ThermalHotDetail,
				Glow = current.ThermalGlow,
				GlowRadius = current.ThermalGlowRadius,
				Noise = current.ThermalNoise,
				Time = (float)(Clock.Elapsed.TotalSeconds % 3600.0),
				DepthTolerance = current.ThermalDepthTolerance,
				Width = (uint)resolution.X,
				Height = (uint)resolution.Y,
				HasHeat = (_heat.HasValue ? 1u : 0u)
			};
			using Keen.VRage.Render12.Resources.BindableBuffers.TransientConstantBuffer cb = Keen.VRage.Render12.Core.CoreSystems.BindableBuffers.CreateTransientConstantBuffer("SE2NightVision.Thermal", in data);
			Keen.VRage.Render12.Utils.RootParameterBuilder rootParameterBuilder = new Keen.VRage.Render12.Utils.RootParameterBuilder(commandList);
			rootParameterBuilder.AddCBV(cb);
			rootParameterBuilder.AddUAV(ldrDst);
			rootParameterBuilder.AddNullableSRV(_heat?.Resource);
			rootParameterBuilder.AddNullableSRV(_heatDepth?.Resource.DepthTexture);
			rootParameterBuilder.AddSRV(Keen.VRage.Render12.Core.CoreSystems.ScreenBuffers.DepthStencilBuffer.DepthTexture);
			commandList.Dispatch(pso, (resolution.X + 7) / 8, (resolution.Y + 7) / 8, 1);
			commandList.ClearBindings();
			if (!_loggedDispatch)
			{
				_loggedDispatch = true;
				NightVisionPlugin.Log($"[NightVision] Thermal pass running ({resolution.X}x{resolution.Y}, heat={_heat.HasValue}).");
			}
		}
		catch (Exception value)
		{
			_failed = true;
			NightVisionPlugin.Log($"[NightVision] Thermal pass failed, disabled: {value}");
		}
		finally
		{
			ReturnHeat();
		}
	}

	private static void ReturnHeat()
	{
		Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableRenderTargetTexture>? heat = _heat;
		if (heat.HasValue)
		{
			Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableRenderTargetTexture> valueOrDefault = heat.GetValueOrDefault();
			Keen.VRage.Render12.Core.CoreSystems.BindableTexturePool.Return(valueOrDefault);
		}
		Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableDepthStencilTexture>? heatDepth = _heatDepth;
		if (heatDepth.HasValue)
		{
			Keen.VRage.Render12.Resources.BindableTextures.Borrowed<Keen.VRage.Render12.Resources.BindableTextures.ResizableDepthStencilTexture> valueOrDefault2 = heatDepth.GetValueOrDefault();
			Keen.VRage.Render12.Core.CoreSystems.BindableTexturePool.Return(valueOrDefault2);
		}
		_heat = null;
		_heatDepth = null;
	}
}
