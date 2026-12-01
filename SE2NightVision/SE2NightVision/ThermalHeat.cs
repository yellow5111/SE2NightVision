using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Keen.Game2.Client.WorldObjects.Character;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Movement;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.ResourceDistribution.Resources;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Game.Client.Render;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Memory;
using Keen.VRage.Render.Contracts;
using Keen.VRage.Render.Data;
using NoAlloq;

namespace SE2NightVision;

internal static class ThermalHeat
{
	private sealed class Applied
	{
		public required WeakReference<Entity> Entity;

		public bool IsCharacter;

		public float From;

		public float To;

		public float Current;

		public long StartMs;

		public bool Transitioning;

		public int Code = -1;

		public IDisposable? Handle;

		public int SeenScan;

		public int NoRendererScan = -1;
	}

	private sealed class ServerGrid
	{
		public Vector3D Position;

		public int BlockCount;

		public readonly Dictionary<(Vector3I, Guid), int> Levels = new Dictionary<(Vector3I, Guid), int>();

		public bool Taken;
	}

	public const int MaxLevel = 4;

	private static readonly Guid ElectricityGuid = new Guid("bcded093-f5c0-4997-af3a-a6fbd853ad66");

	private static readonly ConditionalWeakTable<Entity, Applied> AppliedByEntity = new ConditionalWeakTable<Entity, Applied>();

	private static readonly List<Applied> AppliedList = new List<Applied>();

	private static readonly List<Applied> Transitioning = new List<Applied>();

	private static int _scan;

	private static bool _active;

	private static long _lastScanMs;

	private static bool _scanNow = true;

	private static long _nowMs;

	private static int _refreshes;

	public static volatile bool HasHighlights;

	private static int[] _lastCounts = new int[5];

	public static ColorSRGB ColorFor(int code)
	{
		return new ColorSRGB((byte)Math.Clamp(code, 0, 255), (byte)0, byte.MaxValue, byte.MaxValue);
	}

	private static int Encode(float heat)
	{
		return (int)MathF.Round(Math.Clamp(heat, 0f, 4f) / 4f * 255f);
	}

	public static void Tick()
	{
		if (VisionModes.Mode != VisionMode.Thermal)
		{
			if (_active)
			{
				ClearAll("thermal off");
			}
		}
		else if (Sessions.Client != null)
		{
			_active = true;
			_nowMs = Environment.TickCount64;
			if (_scanNow || (float)(_nowMs - _lastScanMs) >= VisionConfig.Current.ThermalScanInterval * 1000f)
			{
				_scanNow = false;
				_lastScanMs = _nowMs;
				Scan();
			}
			Animate();
		}
	}

	private static void Scan()
	{
		Session client = Sessions.Client;
		Session server = Sessions.Server;
		_scan++;
		List<ServerGrid> list = ((server != null) ? ReadServerLevels(server) : null);
		int[] counts = new int[5];
		int num = 0;
		int noRenderer = 0;
		foreach (Entity item in client.GetEntitiesOfType<CubeGridComponent>())
		{
			CubeGridComponent cubeGridComponent = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent == null)
			{
				continue;
			}
			Dictionary<(Vector3I, Guid), int> levels = null;
			if (list != null)
			{
				levels = MatchServerGrid(cubeGridComponent, list);
				if (levels == null)
				{
					num++;
				}
			}
			cubeGridComponent.VisitAllBlocksWithComponent((CubeBlockComponent block) =>
			{
				int num3 = 1;
				if (levels != null && levels.TryGetValue((block.AABB.Min, ((Definition)(object)block.Definition).Guid), out var value))
				{
					num3 = value;
				}
				if (!SetTarget(block.Entity, num3, isCharacter: false))
				{
					int num4 = noRenderer;
					noRenderer = num4 + 1;
				}
				counts[num3]++;
			}, includeSubgrids: false);
		}
		int num2 = Math.Clamp(VisionConfig.Current.ThermalCharacterLevel, 0, 4);
		foreach (Entity item2 in client.GetEntitiesOfType<CharacterRenderComponent>())
		{
			if (num2 > 0 && SetTarget(item2, num2, isCharacter: true))
			{
				counts[num2]++;
			}
		}
		PruneUnseen();
		HasHighlights = AppliedList.Count > 0;
		if (!counts.AsSpan().SequenceEqual(_lastCounts))
		{
			_lastCounts = counts;
			NightVisionPlugin.Log($"[NightVision] Thermal heat targets: L1={counts[1]} L2={counts[2]} L3={counts[3]} L4={counts[4]} (server={((server != null) ? "yes" : "no")}, unpaired grids={num}, no renderer={noRenderer}, transitioning={Transitioning.Count}, highlight refreshes since last={_refreshes})");
			_refreshes = 0;
		}
	}

	private static bool SetTarget(Entity entity, int level, bool isCharacter)
	{
		bool isNew = false;
		Applied value = AppliedByEntity.GetValue(entity, (Entity _) =>
		{
			isNew = true;
			Applied applied = new Applied
			{
				Entity = new WeakReference<Entity>(entity),
				IsCharacter = isCharacter
			};
			AppliedList.Add(applied);
			return applied;
		});
		value.SeenScan = _scan;
		if (isNew)
		{
			value.From = (value.To = (value.Current = level));
		}
		else if ((float)level != value.To)
		{
			value.From = value.Current;
			value.To = level;
			value.StartMs = _nowMs;
			if (!value.Transitioning)
			{
				value.Transitioning = true;
				Transitioning.Add(value);
			}
		}
		if (value.Handle == null && value.NoRendererScan >= 0 && _scan - value.NoRendererScan < 40)
		{
			return false;
		}
		return Push(entity, value);
	}

	private static void Animate()
	{
		float num = Math.Max(0.01f, VisionConfig.Current.ThermalTransitionSeconds) * 1000f;
		for (int num2 = Transitioning.Count - 1; num2 >= 0; num2--)
		{
			Applied applied = Transitioning[num2];
			float num3 = (float)(_nowMs - applied.StartMs) / num;
			if (num3 >= 1f)
			{
				applied.Current = applied.To;
				applied.Transitioning = false;
				Transitioning.RemoveAt(num2);
			}
			else
			{
				applied.Current = applied.From + (applied.To - applied.From) * num3;
			}
			if (applied.Entity.TryGetTarget(out Entity target))
			{
				Push(target, applied);
			}
		}
	}

	private static bool Push(Entity entity, Applied state)
	{
		int num = Encode(state.Current);
		if (num == state.Code && state.Handle != null)
		{
			return true;
		}
		state.Handle?.Dispose();
		state.Handle = null;
		state.Code = num;
		_refreshes++;
		HighlightProperties properties = new HighlightProperties(ColorFor(num), 0f);
		if (state.IsCharacter)
		{
			CharacterRenderComponent characterRenderComponent = entity.TryGet<CharacterRenderComponent>();
			if (characterRenderComponent == null || !characterRenderComponent.RenderModelEntity.IsValid)
			{
				return false;
			}
			RenderContracts renderContracts = entity.GetSession()?.Get<RenderContracts>();
			if (renderContracts == null)
			{
				return false;
			}
			state.Handle = renderContracts.GetMeshEffectSystem().CreateHighlight(characterRenderComponent.RenderModelEntity, properties);
		}
		else
		{
			state.Handle = entity.SingleOrDefault<IHighlightable>()?.AddHighlight(properties, null);
			state.NoRendererScan = ((state.Handle == null) ? _scan : (-1));
		}
		return state.Handle != null;
	}

	private static void PruneUnseen()
	{
		for (int num = AppliedList.Count - 1; num >= 0; num--)
		{
			Applied applied = AppliedList[num];
			if (!applied.Entity.TryGetTarget(out Entity _) || applied.SeenScan != _scan)
			{
				Release(applied);
				AppliedList.RemoveAt(num);
			}
		}
		Transitioning.RemoveAll((Applied s) => !s.Transitioning);
	}

	private static void Release(Applied state)
	{
		try
		{
			state.Handle?.Dispose();
		}
		catch
		{
		}
		state.Handle = null;
		state.Code = -1;
		state.Transitioning = false;
		if (state.Entity.TryGetTarget(out Entity target))
		{
			AppliedByEntity.Remove(target);
		}
	}

	public static void ClearAll(string why)
	{
		foreach (Applied applied in AppliedList)
		{
			Release(applied);
		}
		int count = AppliedList.Count;
		AppliedList.Clear();
		Transitioning.Clear();
		_scanNow = true;
		HasHighlights = false;
		_active = false;
		_lastCounts = new int[5];
		NightVisionPlugin.Log($"[NightVision] Thermal highlights removed ({count}, {why}).");
	}

	private static List<ServerGrid> ReadServerLevels(Session server)
	{
		List<ServerGrid> list = new List<ServerGrid>();
		foreach (Entity item in server.GetEntitiesOfType<CubeGridComponent>())
		{
			CubeGridComponent cubeGridComponent = item.TryGet<CubeGridComponent>();
			if (cubeGridComponent != null)
			{
				ServerGrid sg = new ServerGrid
				{
					Position = item.Data.GetWorldTransform().Position
				};
				cubeGridComponent.VisitAllBlocksWithComponent((CubeBlockComponent block) =>
				{
					sg.Levels[(block.AABB.Min, ((Definition)(object)block.Definition).Guid)] = ServerLevel(block.Entity);
					sg.BlockCount++;
				}, includeSubgrids: false);
				list.Add(sg);
			}
		}
		return list;
	}

	private static int ServerLevel(Entity block)
	{
		if (block.TryGet<ThrusterComponent>() != null)
		{
			if (!block.Data.Has<IsThrusting>())
			{
				return 1;
			}
			return 4;
		}
		bool flag = false;
		bool flag2 = false;
		using Buffer<ResourceNodeData, Inline4<ResourceNodeData>> buffer = Keen.VRage.Library.Memory.Buffer.Inline4<ResourceNodeData>("SE2NightVision.Heat");
		SpanEnumerable<Component, IResourceNode, NoAlloq.Producers.SecondaryWhereDelegateProducer<Component, IResourceNode, NoAlloq.Producers.OfTypeProducer<Component, IResourceNode>>>.Enumerator enumerator = block.All<IResourceNode>().GetEnumerator();
		while (enumerator.MoveNext())
		{
			enumerator.Current.GetResources(buffer);
		}
		BufferReference<ResourceNodeData>.Enumerator enumerator2 = buffer.GetEnumerator();
		try
		{
			while (enumerator2.MoveNext())
			{
				ResourceNodeData current = enumerator2.Current;
				ResourceTypeDefinition resource = current.Resource;
				if (resource != null && (!(resource.Guid != ElectricityGuid) || resource.DebugName.Contains("Electricity", StringComparison.OrdinalIgnoreCase)) && !((double)current.Current <= 1E-06))
				{
					if (current.IsConsumer)
					{
						flag2 = true;
					}
					else
					{
						flag = true;
					}
				}
			}
		}
		finally
		{
			enumerator2.Dispose();
		}
		return flag ? 3 : ((!flag2) ? 1 : 2);
	}

	private static Dictionary<(Vector3I, Guid), int>? MatchServerGrid(CubeGridComponent clientGrid, List<ServerGrid> serverGrids)
	{
		int count = 0;
		clientGrid.VisitAllBlocksWithComponent((CubeBlockComponent _) =>
		{
			count++;
		}, includeSubgrids: false);
		Vector3D position = clientGrid.Entity.Data.GetWorldTransform().Position;
		ServerGrid serverGrid = null;
		double num = 10000.0;
		foreach (ServerGrid serverGrid2 in serverGrids)
		{
			if (!serverGrid2.Taken && serverGrid2.BlockCount == count)
			{
				Vector3D vector3D = serverGrid2.Position - position;
				double num2 = vector3D.X * vector3D.X + vector3D.Y * vector3D.Y + vector3D.Z * vector3D.Z;
				if (num2 < num)
				{
					num = num2;
					serverGrid = serverGrid2;
				}
			}
		}
		if (serverGrid == null)
		{
			return null;
		}
		serverGrid.Taken = true;
		return serverGrid.Levels;
	}
}
