using System;
using System.Collections.Generic;
using Godot;
using Godot.Collections;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Logging;

namespace MegaCrit.Sts2.Core.Nodes.Pooling;

public class NodePool
{
	private static readonly System.Collections.Generic.Dictionary<Type, INodePool> _pools = new System.Collections.Generic.Dictionary<Type, INodePool>();

	public static NodePool<T> Init<T>(string scenePath, int prewarmCount) where T : Node, IPoolable
	{
		Type typeFromHandle = typeof(T);
		if (_pools.TryGetValue(typeFromHandle, out INodePool _))
		{
			throw new InvalidOperationException($"Tried to init NodePool for type {typeof(T)} but it's already initialized!");
		}
		NodePool<T> nodePool = new NodePool<T>(scenePath, prewarmCount);
		_pools[typeFromHandle] = nodePool;
		return nodePool;
	}

	public static IPoolable Get(Type type)
	{
		if (!_pools.TryGetValue(type, out INodePool value))
		{
			throw new InvalidOperationException($"Tried to get pool for type {type} before it was initialized!");
		}
		return value.Get();
	}

	public static void Free(IPoolable poolable)
	{
		Type type = poolable.GetType();
		if (!_pools.TryGetValue(type, out INodePool value))
		{
			throw new InvalidOperationException($"Tried to get pool for type {type} before it was initialized!");
		}
		value.Free(poolable);
	}

	public static T Get<T>() where T : Node, IPoolable
	{
		return (T)Get(typeof(T));
	}

	public static void Free<T>(T obj) where T : Node, IPoolable
	{
		Free((IPoolable)obj);
	}
}
public class NodePool<T> : INodePool where T : Node, IPoolable
{
	private static Variant _nameStr = Variant.CreateFrom("name");

	private static Variant _callableStr = Variant.CreateFrom("callable");

	private static Variant _signalStr = Variant.CreateFrom("signal");

	private static StringName[]? _cachedRootSignals;

	private readonly string _scenePath;

	private readonly List<T> _freeObjects = new List<T>();

	private readonly HashSet<T> _usedObjects = new HashSet<T>();

	/// <summary>
	/// WARNING: ONLY USE THIS PROPERTY FOR DEBUGGING!
	/// All of this pool's free objects.
	/// </summary>
	public IReadOnlyList<T> DebugFreeObjects => _freeObjects;

	public NodePool(string scenePath, int prewarmCount = 0)
	{
		_scenePath = scenePath;
		for (int i = 0; i < prewarmCount; i++)
		{
			_freeObjects.Add(Instantiate());
		}
	}

	IPoolable INodePool.Get()
	{
		return Get();
	}

	void INodePool.Free(IPoolable poolable)
	{
		Free((T)poolable);
	}

	public T Get()
	{
		T val;
		if (_freeObjects.Count > 0)
		{
			List<T> freeObjects = _freeObjects;
			val = freeObjects[freeObjects.Count - 1];
			_freeObjects.RemoveAt(_freeObjects.Count - 1);
		}
		else
		{
			val = Instantiate();
		}
		_usedObjects.Add(val);
		val.OnReturnedFromPool();
		return val;
	}

	public void Free(T obj)
	{
		if (!_usedObjects.Contains(obj))
		{
			if (_freeObjects.Contains(obj))
			{
				Log.Error($"Tried to free object {obj} ({obj.GetType()}) back to pool {typeof(NodePool<T>)} but it's already been freed!");
			}
			else
			{
				Log.Error($"Tried to free object {obj} ({obj.GetType()}) back to pool {typeof(NodePool<T>)} but it's not part of the pool!");
				obj.QueueFreeSafelyNoPool();
			}
		}
		else
		{
			DisconnectIncomingAndOutgoingSignals(obj);
			_usedObjects.Remove(obj);
			_freeObjects.Add(obj);
			obj.OnFreedToPool();
		}
	}

	private T Instantiate()
	{
		T val = PreloadManager.Cache.GetScene(_scenePath).Instantiate<T>(PackedScene.GenEditState.Disabled);
		val.OnInstantiated();
		return val;
	}

	private void DisconnectIncomingAndOutgoingSignals(Node obj)
	{
		// External callers only connect to signals on the pooled root node itself (e.g. NCard / NGridCardHolder).
		// Caching the root signal name table once per pooled type and skipping recursive GetSignalList() scans
		// across 40+ internal child controls eliminates ~80,000 native interop dictionary allocations per grid close.
		StringName[] signalNames = GetOrCacheRootSignalNames(obj);
		for (int i = 0; i < signalNames.Length; i++)
		{
			Array<Dictionary> connections = obj.GetSignalConnectionList(signalNames[i]);
			for (int j = 0; j < connections.Count; j++)
			{
				Dictionary signalConnection = connections[j];
				Callable callable = signalConnection[_callableStr].AsCallable();
				Signal signal2 = signalConnection[_signalStr].AsSignal();
				DisconnectSignal(callable, signal2);
			}
		}
		Array<Dictionary> incoming = obj.GetIncomingConnections();
		for (int k = 0; k < incoming.Count; k++)
		{
			Dictionary incomingConnection = incoming[k];
			Callable callable2 = incomingConnection[_callableStr].AsCallable();
			Signal signal3 = incomingConnection[_signalStr].AsSignal();
			DisconnectSignal(callable2, signal3);
		}
	}

	private static StringName[] GetOrCacheRootSignalNames(Node obj)
	{
		if (_cachedRootSignals != null)
		{
			return _cachedRootSignals;
		}
		Array<Dictionary> rawSignals = obj.GetSignalList();
		StringName[] names = new StringName[rawSignals.Count];
		for (int i = 0; i < rawSignals.Count; i++)
		{
			names[i] = rawSignals[i][_nameStr].AsStringName();
		}
		_cachedRootSignals = names;
		return names;
	}

	private void DisconnectSignal(Callable callable, Signal signal)
	{
		GodotObject target = callable.Target;
		if ((target == null && callable.Method == null && (object)callable.Delegate == null) || (target != null && !GodotObject.IsInstanceValid(target)))
		{
			return;
		}
		StringName name = signal.Name;
		Node node = target as Node;
		if (node != null && !node.IsInsideTree())
		{
			return;
		}
		GodotObject owner = signal.Owner;
		if (GodotObject.IsInstanceValid(owner))
		{
			Node node2 = owner as Node;
			if (node != null && node.HasSignal(name) && node.IsConnected(name, callable))
			{
				node.Disconnect(name, callable);
			}
			else if (node2 != null && node2.HasSignal(name) && node2.IsConnected(name, callable))
			{
				node2.Disconnect(name, callable);
			}
		}
	}
}
