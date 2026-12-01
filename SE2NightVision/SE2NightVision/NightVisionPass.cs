using System;
using System.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render12.Core;
using Keen.VRage.Render12.Core.CommandLists;
using Keen.VRage.Render12.Resources.BindableBuffers;
using Keen.VRage.Render12.Resources.PipelineStates;
using Keen.VRage.Render12.Resources.RootSignature;
using Keen.VRage.Render12.Resources.Views;
using Keen.VRage.Render12.Utils;
using Vortice.Direct3D12;

namespace SE2NightVision;

internal static class NightVisionPass
{
	private struct Constants
	{
		public float PhosphorR;

		public float PhosphorG;

		public float PhosphorB;

		public float Mix;

		public float Gamma;

		public float Gain;

		public float Black;

		public float White;

		public float Grain;

		public float Vignette;

		public float Time;

		public float Unused;

		public uint Width;

		public uint Height;

		public uint Pad0;

		public uint Pad1;
	}

	private static readonly ComputeShaderProgram Program = new ComputeShaderProgram("NightVisionMonotone.hlsl", () => new Keen.VRage.Render12.Resources.RootSignature.RootParameter[2]
	{
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateCBV<Keen.VRage.Render12.Resources.Views.IConstantBufferView>(0, 0, ShaderVisibility.All),
		Keen.VRage.Render12.Resources.RootSignature.RootParameter.CreateUAV<Keen.VRage.Render12.Resources.Views.IRWTexture2DView>(0, 0, ShaderVisibility.All)
	});

	private static readonly Stopwatch Clock = Stopwatch.StartNew();

	private static bool _failed;

	private static bool _loggedFirstDispatch;

	public static void PollSource()
	{
		Program.PollSource();
	}

	public static void ToneMappingPostfix(Keen.VRage.Render12.Core.CommandLists.ComputeCommandList commandList, Keen.VRage.Render12.Resources.Views.IRWTexture2DView ldrDst)
	{
		ThermalPass.AfterToneMapping(commandList, ldrDst);
		if (_failed || VisionModes.Mode != VisionMode.Night)
		{
			return;
		}
		VisionConfig current = VisionConfig.Current;
		if (current.MonoMix <= 0f)
		{
			return;
		}
		try
		{
			if (!Program.TryGetPso(out Keen.VRage.Render12.Resources.PipelineStates.ComputePSO pso))
			{
				return;
			}
			Vector2I resolution = ldrDst.Resolution;
			Constants data = new Constants
			{
				PhosphorR = (float)(int)current.PhosphorR / 255f,
				PhosphorG = (float)(int)current.PhosphorG / 255f,
				PhosphorB = (float)(int)current.PhosphorB / 255f,
				Mix = Math.Clamp(current.MonoMix, 0f, 1f),
				Gamma = current.MonoGamma,
				Gain = current.MonoGain,
				Black = current.BlackLevel,
				White = current.HighlightWhiten,
				Grain = current.Grain,
				Vignette = current.Vignette,
				Time = (float)(Clock.Elapsed.TotalSeconds % 3600.0),
				Width = (uint)resolution.X,
				Height = (uint)resolution.Y
			};
			using Keen.VRage.Render12.Resources.BindableBuffers.TransientConstantBuffer cb = Keen.VRage.Render12.Core.CoreSystems.BindableBuffers.CreateTransientConstantBuffer("SE2NightVision.Constants", in data);
			Keen.VRage.Render12.Utils.RootParameterBuilder rootParameterBuilder = new Keen.VRage.Render12.Utils.RootParameterBuilder(commandList);
			rootParameterBuilder.AddCBV(cb);
			rootParameterBuilder.AddUAV(ldrDst);
			commandList.Dispatch(pso, (resolution.X + 7) / 8, (resolution.Y + 7) / 8, 1);
			commandList.ClearBindings();
			if (!_loggedFirstDispatch)
			{
				_loggedFirstDispatch = true;
				NightVisionPlugin.Log($"[NightVision] Monotone pass running ({resolution.X}x{resolution.Y}).");
			}
		}
		catch (Exception value)
		{
			_failed = true;
			NightVisionPlugin.Log($"[NightVision] Monotone pass failed, disabled: {value}");
		}
	}
}
