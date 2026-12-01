using System;
using System.IO;
using Keen.VRage.Core.Render;
using Keen.VRage.Library.Threading;
using Keen.VRage.Render12.Core;
using Keen.VRage.Render12.Resources.PipelineStates;
using Keen.VRage.Render12.Resources.RootSignature;
using Keen.VRage.Render12.Resources.Shaders;
using Vortice.Direct3D12;

namespace SE2NightVision;

internal sealed class ComputeShaderProgram
{
	private sealed record Source(int Version, string RelativePath, string Text);

	private readonly string _fileName;

	private readonly string _name;

	private readonly Func<Keen.VRage.Render12.Resources.RootSignature.RootParameter[]> _rootParameters;

	private volatile Source? _source;

	private DateTime _stamp;

	private bool _missingLogged;

	private Source? _compiling;

	private Task<Keen.VRage.Render12.Resources.PipelineStates.ComputePSO>? _task;

	private Keen.VRage.Render12.Resources.PipelineStates.ComputePSO? _pso;

	public ComputeShaderProgram(string fileName, Func<Keen.VRage.Render12.Resources.RootSignature.RootParameter[]> rootParameters)
	{
		_fileName = fileName;
		_name = Path.GetFileNameWithoutExtension(fileName);
		_rootParameters = rootParameters;
	}

	public void PollSource()
	{
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(typeof(ComputeShaderProgram).Assembly.Location) ?? ".", _fileName);
			if (!File.Exists(text))
			{
				if (!_missingLogged)
				{
					_missingLogged = true;
					NightVisionPlugin.Log($"[NightVision] Shader file missing: {text} - {_name} disabled.");
				}
				return;
			}
			_missingLogged = false;
			DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(text);
			if (!(lastWriteTimeUtc == _stamp))
			{
				_stamp = lastWriteTimeUtc;
				int num = (_source?.Version ?? 0) + 1;
				string relativePath = new ShaderFileHandle($"PostProcess\\SE2NightVision\\{_name}_v{num}.hlsl").RelativePath;
				_source = new Source(num, relativePath, File.ReadAllText(text));
				NightVisionPlugin.Log($"[NightVision] Shader {_name} v{num} loaded.");
			}
		}
		catch (Exception ex)
		{
			NightVisionPlugin.Log("[NightVision] Shader " + _name + " source error: " + ex.Message);
		}
	}

	public bool TryGetPso(out Keen.VRage.Render12.Resources.PipelineStates.ComputePSO pso)
	{
		pso = null;
		Source source = _source;
		if (source == null)
		{
			return false;
		}
		if ((object)source != _compiling)
		{
			_compiling = source;
			_task = null;
			if (Register(source))
			{
				Keen.VRage.Render12.Resources.RootSignature.RootSignature rootSignature = Keen.VRage.Render12.Core.CoreSystems.RootSignatures.GetRootSignature("SE2NightVision." + _name, RootSignatureFlags.None, _rootParameters());
				_task = Keen.VRage.Render12.Core.CoreSystems.ComputePSOs.CreateAsync($"SE2NightVision.{_name}_v{source.Version}", rootSignature, new Keen.VRage.Render12.Resources.Shaders.ShaderDescription(new ShaderFileHandle(source.RelativePath)), userHandlesError: true);
				NightVisionPlugin.Log($"[NightVision] Compiling {_name} v{source.Version}...");
			}
		}
		Task<Keen.VRage.Render12.Resources.PipelineStates.ComputePSO>? task = _task;
		if (task.HasValue)
		{
			Task<Keen.VRage.Render12.Resources.PipelineStates.ComputePSO> valueOrDefault = task.GetValueOrDefault();
			if (valueOrDefault.GetAwaiter().IsCompleted)
			{
				_task = null;
				Keen.VRage.Render12.Resources.PipelineStates.ComputePSO computePSO = null;
				try
				{
					computePSO = valueOrDefault.GetAwaiter().GetResult();
				}
				catch (Exception ex)
				{
					NightVisionPlugin.Log($"[NightVision] {_name} v{source.Version} compile threw: {ex.Message}");
				}
				if (computePSO != null && computePSO.IsValid())
				{
					_pso = computePSO;
					NightVisionPlugin.Log($"[NightVision] {_name} v{source.Version} ready.");
				}
				else
				{
					NightVisionPlugin.Log($"[NightVision] {_name} v{source.Version} FAILED to compile - see the game's Render12 log. " + ((_pso != null) ? "Keeping the previous version." : "Pass off until fixed."));
				}
			}
		}
		if (_pso == null)
		{
			return false;
		}
		pso = _pso;
		return true;
	}

	private bool Register(Source src)
	{
		Keen.VRage.Render12.Resources.Shaders.ShaderFileCacheManager shaderFileCache = Keen.VRage.Render12.Core.CoreSystems.ShaderFileCache;
		ShaderFileHandle shaderFileHandle = new ShaderFileHandle(src.RelativePath);
		Keen.VRage.Render12.Resources.Shaders.ShaderFileCache.Result result = Keen.VRage.Render12.Resources.Shaders.ShaderFileCache.Create(src.Text, shaderFileHandle, shaderFileCache._allocationGroup);
		if (result.HasError)
		{
			NightVisionPlugin.Log($"[NightVision] {_name} v{src.Version} rejected by the engine: {result.ErrorMsg}");
			return false;
		}
		shaderFileCache._fileCacheByHandle[shaderFileHandle] = result.Cache;
		shaderFileCache._existenceByFile[shaderFileHandle] = true;
		return true;
	}
}
