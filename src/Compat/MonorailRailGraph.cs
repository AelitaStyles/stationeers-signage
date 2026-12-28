// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;

namespace Signage.Compat;

/// <summary>
/// Pure-data description of a single Mon-O-Rail track piece for switch-agnostic graph analysis.
/// </summary>
public sealed class MonorailRailSpec {
	public long ReferenceId { get; }
	public bool IsStop { get; }
	public List<int> RailEndIndices { get; }
	public List<(int fromEnd, int toEnd)> InternalExits { get; }

	/// <summary>Initialises a rail node specification with its rail open-end indices and allowed internal traversals.</summary>
	public MonorailRailSpec(
		long referenceId,
		bool isStop,
		List<int> railEndIndices,
		List<(int fromEnd, int toEnd)> internalExits
	) {
		ReferenceId = referenceId;
		IsStop = isStop;
		RailEndIndices = railEndIndices ?? new List<int>();
		InternalExits = internalExits ?? new List<(int fromEnd, int toEnd)>();
	}
}

/// <summary>
/// Undirected physical seam linking two Mon-O-Rail open ends at the same grid cell.
/// </summary>
public readonly struct MonorailEndLink {
	public readonly long RailA;
	public readonly int EndA;
	public readonly long RailB;
	public readonly int EndB;

	/// <summary>Initialises a physical end-to-end rail connection.</summary>
	public MonorailEndLink(long railA, int endA, long railB, int endB) {
		RailA = railA;
		EndA = endA;
		RailB = railB;
		EndB = endB;
	}
}

/// <summary>
/// Physically connected Mon-O-Rail island collapsed across all switch branches, with stable ID,
/// ordered stops, and direct drivable stop-to-stop edges.
/// </summary>
public sealed class MonorailIsland {
	public long RouteId { get; set; }
	public string LineName { get; set; } = string.Empty;
	public bool HasPrefixName { get; set; }
	public bool Looping { get; set; }
	public List<long> OrderedStopIds { get; } = new();
	public List<(long a, long b)> StopEdges { get; } = new();
	public HashSet<long> RailIds { get; } = new();
}

/// <summary>
/// Projected schematic graph for one enabled line after contracting disabled stops and merging platforms.
/// </summary>
public sealed class ProjectedStopGraph {
	public List<string> NodeKeys { get; } = new();
	public List<(string a, string b)> Edges { get; } = new();
	public bool Looping { get; set; }
}

/// <summary>
/// Builds switch-agnostic physical Mon-O-Rail islands and station-to-station adjacency graphs
/// so switches, passing loops, and depot spurs never fracture a rail line into separate routes.
/// </summary>
public static class MonorailRailGraph {
	/// <summary>
	/// Groups physically connected rails across all switch branches into islands with stable IDs
	/// (minimum rail ReferenceId) and direct drivable stop-to-stop track edges.
	/// </summary>
	public static List<MonorailIsland> BuildIslands(
		IReadOnlyList<MonorailRailSpec> rails,
		IReadOnlyList<MonorailEndLink> links
	) {
		List<MonorailIsland> islands = new();
		if (rails == null || rails.Count == 0) {
			return islands;
		}

		Dictionary<long, MonorailRailSpec> railById = IndexRails(rails);
		Dictionary<long, List<long>> railNeighbors = BuildUndirectedRailNeighbors(railById, links);
		Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> endLinks = BuildEndLinkMap(railById, links);

		HashSet<long> visited = new();
		List<long> sortedIds = new(railById.Keys);
		sortedIds.Sort();

		for (int i = 0; i < sortedIds.Count; i++) {
			long seed = sortedIds[i];
			if (!visited.Add(seed)) continue;

			List<long> component = CollectComponent(seed, railNeighbors, visited);
			MonorailIsland island = MonorailStopGraphBuilder.BuildIsland(component, railById, endLinks);
			if (island != null) {
				islands.Add(island);
			}
		}

		islands.Sort((a, b) => a.RouteId.CompareTo(b.RouteId));
		return islands;
	}

	/// <summary>
	/// Projects an island's stop graph onto enabled, optionally merged schematic node keys,
	/// contracting disabled stops so disabling a spur or intermediate stop never breaks the line.
	/// </summary>
	public static ProjectedStopGraph ProjectActiveStopGraph(
		IReadOnlyList<long> stopIds,
		IReadOnlyList<(long a, long b)> stopEdges,
		IReadOnlyDictionary<long, string> enabledStopToNodeKey
	) => MonorailActiveGraphProjector.Project(stopIds, stopEdges, enabledStopToNodeKey);

	private static Dictionary<long, MonorailRailSpec> IndexRails(IReadOnlyList<MonorailRailSpec> rails) {
		Dictionary<long, MonorailRailSpec> map = new(rails.Count);
		for (int i = 0; i < rails.Count; i++) {
			MonorailRailSpec spec = rails[i];
			if (spec != null && spec.ReferenceId != 0L && !map.ContainsKey(spec.ReferenceId)) {
				map[spec.ReferenceId] = spec;
			}
		}
		return map;
	}

	private static Dictionary<long, List<long>> BuildUndirectedRailNeighbors(
		Dictionary<long, MonorailRailSpec> railById,
		IReadOnlyList<MonorailEndLink> links
	) {
		Dictionary<long, List<long>> adj = new(railById.Count);
		if (links == null) return adj;

		for (int i = 0; i < links.Count; i++) {
			MonorailEndLink link = links[i];
			if (link.RailA == link.RailB || !railById.ContainsKey(link.RailA) || !railById.ContainsKey(link.RailB)) {
				continue;
			}
			AddUnique(adj, link.RailA, link.RailB);
			AddUnique(adj, link.RailB, link.RailA);
		}
		return adj;
	}

	private static Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> BuildEndLinkMap(
		Dictionary<long, MonorailRailSpec> railById,
		IReadOnlyList<MonorailEndLink> links
	) {
		Dictionary<(long, int), List<(long, int)>> map = new();
		if (links == null) return map;

		for (int i = 0; i < links.Count; i++) {
			MonorailEndLink link = links[i];
			if (link.RailA == link.RailB || !railById.ContainsKey(link.RailA) || !railById.ContainsKey(link.RailB)) {
				continue;
			}
			var keyA = (link.RailA, link.EndA);
			var keyB = (link.RailB, link.EndB);
			AddUnique(map, keyA, keyB);
			AddUnique(map, keyB, keyA);
		}
		return map;
	}

	private static List<long> CollectComponent(
		long seed,
		Dictionary<long, List<long>> railNeighbors,
		HashSet<long> visited
	) {
		List<long> component = new();
		Queue<long> queue = new();
		queue.Enqueue(seed);

		while (queue.Count > 0) {
			long cur = queue.Dequeue();
			component.Add(cur);
			if (!railNeighbors.TryGetValue(cur, out List<long> neighbors)) continue;
			for (int i = 0; i < neighbors.Count; i++) {
				if (visited.Add(neighbors[i])) {
					queue.Enqueue(neighbors[i]);
				}
			}
		}
		return component;
	}

	internal static void AddUnique<TKey, TVal>(Dictionary<TKey, List<TVal>> dict, TKey key, TVal value) {
		if (!dict.TryGetValue(key, out List<TVal> list)) {
			list = new List<TVal>(2);
			dict[key] = list;
		}
		if (!list.Contains(value)) {
			list.Add(value);
		}
	}
}

/// <summary>
/// Extracts direct drivable station-to-station edges and deterministic track ordering for one physical rail island.
/// </summary>
internal static class MonorailStopGraphBuilder {
	internal static MonorailIsland BuildIsland(
		List<long> componentRails,
		Dictionary<long, MonorailRailSpec> railById,
		Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> endLinks
	) {
		List<long> stopIds = new();
		long minRailId = long.MaxValue;
		for (int i = 0; i < componentRails.Count; i++) {
			long id = componentRails[i];
			if (id < minRailId) minRailId = id;
			if (railById[id].IsStop) stopIds.Add(id);
		}

		if (stopIds.Count == 0) {
			return null;
		}

		stopIds.Sort();
		MonorailIsland island = new() { RouteId = minRailId };
		for (int i = 0; i < componentRails.Count; i++) {
			island.RailIds.Add(componentRails[i]);
		}

		Dictionary<(long a, long b), int> edgeHops = new();
		bool hasSelfLoop = false;
		for (int i = 0; i < stopIds.Count; i++) {
			if (ExploreFromStop(stopIds[i], railById, endLinks, edgeHops)) {
				hasSelfLoop = true;
			}
		}

		PopulateOrderedStopsAndEdges(island, stopIds, edgeHops, hasSelfLoop);
		return island;
	}

	private static bool ExploreFromStop(
		long startStopId,
		Dictionary<long, MonorailRailSpec> railById,
		Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> endLinks,
		Dictionary<(long a, long b), int> edgeHops
	) {
		MonorailRailSpec startSpec = railById[startStopId];
		bool selfLoop = false;

		for (int i = 0; i < startSpec.RailEndIndices.Count; i++) {
			if (TraverseFromStopEnd(startStopId, startSpec.RailEndIndices[i], railById, endLinks, edgeHops)) {
				selfLoop = true;
			}
		}
		return selfLoop;
	}

	private static bool TraverseFromStopEnd(
		long startStopId,
		int departEnd,
		Dictionary<long, MonorailRailSpec> railById,
		Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> endLinks,
		Dictionary<(long a, long b), int> edgeHops
	) {
		if (!endLinks.TryGetValue((startStopId, departEnd), out List<(long railId, int endIdx)> initial)) {
			return false;
		}

		Queue<(long railId, int entryEnd, int hops)> queue = new();
		HashSet<(long railId, int entryEnd)> visited = new();
		EnqueueNeighbors(initial, 1, queue, visited);

		bool selfLoop = false;
		while (queue.Count > 0) {
			var (railId, entryEnd, hops) = queue.Dequeue();
			MonorailRailSpec spec = railById[railId];
			if (spec.IsStop) {
				if (railId == startStopId) {
					if (entryEnd != departEnd) selfLoop = true;
				} else {
					RecordShortestEdge(edgeHops, startStopId, railId, hops);
				}
				continue;
			}

			EnqueueRailExits(spec, entryEnd, hops + 1, endLinks, queue, visited);
		}
		return selfLoop;
	}

	private static void EnqueueRailExits(
		MonorailRailSpec spec,
		int entryEnd,
		int nextHops,
		Dictionary<(long railId, int endIdx), List<(long railId, int endIdx)>> endLinks,
		Queue<(long railId, int entryEnd, int hops)> queue,
		HashSet<(long railId, int entryEnd)> visited
	) {
		for (int i = 0; i < spec.InternalExits.Count; i++) {
			var (fromEnd, toEnd) = spec.InternalExits[i];
			if (fromEnd != entryEnd) continue;
			if (!endLinks.TryGetValue((spec.ReferenceId, toEnd), out List<(long railId, int endIdx)> next)) continue;
			EnqueueNeighbors(next, nextHops, queue, visited);
		}
	}

	private static void EnqueueNeighbors(
		List<(long railId, int endIdx)> neighbors,
		int hops,
		Queue<(long railId, int entryEnd, int hops)> queue,
		HashSet<(long railId, int entryEnd)> visited
	) {
		for (int i = 0; i < neighbors.Count; i++) {
			var target = neighbors[i];
			if (visited.Add(target)) {
				queue.Enqueue((target.railId, target.endIdx, hops));
			}
		}
	}

	private static void RecordShortestEdge(Dictionary<(long a, long b), int> edgeHops, long u, long v, int hops) {
		var key = u < v ? (u, v) : (v, u);
		if (!edgeHops.TryGetValue(key, out int existing) || hops < existing) {
			edgeHops[key] = hops;
		}
	}

	private static void PopulateOrderedStopsAndEdges(
		MonorailIsland island,
		List<long> stopIds,
		Dictionary<(long a, long b), int> edgeHops,
		bool hasSelfLoop
	) {
		Dictionary<long, List<(long neighbor, int hops)>> adj = BuildWeightedAdjacency(stopIds, edgeHops);
		foreach (var kv in edgeHops) {
			island.StopEdges.Add(kv.Key);
		}
		island.StopEdges.Sort((x, y) => x.a != y.a ? x.a.CompareTo(y.a) : x.b.CompareTo(y.b));

		OrderStopsDeterministically(stopIds, adj, island.OrderedStopIds);
		island.Looping = (stopIds.Count == 1 && hasSelfLoop) || HasCycleOfAtLeastThree(stopIds, adj);
	}

	private static Dictionary<long, List<(long neighbor, int hops)>> BuildWeightedAdjacency(
		List<long> stopIds,
		Dictionary<(long a, long b), int> edgeHops
	) {
		Dictionary<long, List<(long neighbor, int hops)>> adj = new(stopIds.Count);
		for (int i = 0; i < stopIds.Count; i++) {
			adj[stopIds[i]] = new List<(long, int)>();
		}
		foreach (var kv in edgeHops) {
			adj[kv.Key.a].Add((kv.Key.b, kv.Value));
			adj[kv.Key.b].Add((kv.Key.a, kv.Value));
		}
		foreach (List<(long neighbor, int hops)> list in adj.Values) {
			list.Sort((x, y) => x.hops != y.hops ? x.hops.CompareTo(y.hops) : x.neighbor.CompareTo(y.neighbor));
		}
		return adj;
	}

	private static void OrderStopsDeterministically(
		List<long> stopIds,
		Dictionary<long, List<(long neighbor, int hops)>> adj,
		List<long> destination
	) {
		HashSet<long> visited = new();
		while (visited.Count < stopIds.Count) {
			long start = PickStartStop(stopIds, adj, visited);
			if (start == 0L) break;
			WalkBranchDfs(start, adj, visited, destination);
		}
	}

	private static long PickStartStop(
		List<long> stopIds,
		Dictionary<long, List<(long neighbor, int hops)>> adj,
		HashSet<long> visited
	) {
		long fallback = 0L;
		for (int i = 0; i < stopIds.Count; i++) {
			long id = stopIds[i];
			if (visited.Contains(id)) continue;
			if (fallback == 0L) fallback = id;
			if (adj[id].Count <= 1) return id;
		}
		return fallback;
	}

	private static void WalkBranchDfs(
		long current,
		Dictionary<long, List<(long neighbor, int hops)>> adj,
		HashSet<long> visited,
		List<long> destination
	) {
		if (!visited.Add(current)) return;
		destination.Add(current);

		List<(long neighbor, int hops)> neighbors = adj[current];
		for (int i = 0; i < neighbors.Count; i++) {
			WalkBranchDfs(neighbors[i].neighbor, adj, visited, destination);
		}
	}

	private static bool HasCycleOfAtLeastThree(
		List<long> stopIds,
		Dictionary<long, List<(long neighbor, int hops)>> adj
	) {
		HashSet<long> visited = new();
		for (int i = 0; i < stopIds.Count; i++) {
			long seed = stopIds[i];
			if (!visited.Add(seed)) continue;
			if (ComponentHasCycle(seed, adj, visited)) return true;
		}
		return false;
	}

	private static bool ComponentHasCycle(
		long seed,
		Dictionary<long, List<(long neighbor, int hops)>> adj,
		HashSet<long> visited
	) {
		int vertexCount = 0;
		int degreeSum = 0;
		Queue<long> queue = new();
		queue.Enqueue(seed);

		while (queue.Count > 0) {
			long cur = queue.Dequeue();
			vertexCount++;
			List<(long neighbor, int hops)> neighbors = adj[cur];
			degreeSum += neighbors.Count;
			for (int i = 0; i < neighbors.Count; i++) {
				if (visited.Add(neighbors[i].neighbor)) {
					queue.Enqueue(neighbors[i].neighbor);
				}
			}
		}

		return vertexCount >= 3 && (degreeSum / 2) >= vertexCount;
	}
}

/// <summary>
/// Contracts disabled stops and merges shared-group platforms on a route's stop graph.
/// </summary>
internal static class MonorailActiveGraphProjector {
	internal static ProjectedStopGraph Project(
		IReadOnlyList<long> stopIds,
		IReadOnlyList<(long a, long b)> stopEdges,
		IReadOnlyDictionary<long, string> enabledStopToNodeKey
	) {
		ProjectedStopGraph result = new();
		if (stopIds == null || stopIds.Count == 0 || enabledStopToNodeKey == null || enabledStopToNodeKey.Count == 0) {
			return result;
		}

		Dictionary<long, HashSet<long>> adj = BuildStopAdjacency(stopIds, stopEdges);
		ContractDisabledStops(stopIds, adj, enabledStopToNodeKey);

		Dictionary<string, HashSet<string>> nodeAdj = CollapseToNodeKeys(adj, enabledStopToNodeKey);
		List<string> canonicalOrder = CollectCanonicalNodeOrder(stopIds, enabledStopToNodeKey);
		PopulateProjectedResult(canonicalOrder, nodeAdj, result);
		return result;
	}

	private static Dictionary<long, HashSet<long>> BuildStopAdjacency(
		IReadOnlyList<long> stopIds,
		IReadOnlyList<(long a, long b)> stopEdges
	) {
		Dictionary<long, HashSet<long>> adj = new(stopIds.Count);
		for (int i = 0; i < stopIds.Count; i++) {
			adj[stopIds[i]] = new HashSet<long>();
		}
		if (stopEdges == null) return adj;

		for (int i = 0; i < stopEdges.Count; i++) {
			var (a, b) = stopEdges[i];
			if (a == b || !adj.ContainsKey(a) || !adj.ContainsKey(b)) continue;
			adj[a].Add(b);
			adj[b].Add(a);
		}
		return adj;
	}

	private static void ContractDisabledStops(
		IReadOnlyList<long> stopIds,
		Dictionary<long, HashSet<long>> adj,
		IReadOnlyDictionary<long, string> enabledStopToNodeKey
	) {
		for (int i = 0; i < stopIds.Count; i++) {
			long id = stopIds[i];
			if (enabledStopToNodeKey.ContainsKey(id) || !adj.TryGetValue(id, out HashSet<long> neighbors)) {
				continue;
			}

			List<long> list = new(neighbors);
			for (int a = 0; a < list.Count; a++) {
				adj[list[a]].Remove(id);
			}
			for (int a = 0; a < list.Count; a++) {
				for (int b = a + 1; b < list.Count; b++) {
					adj[list[a]].Add(list[b]);
					adj[list[b]].Add(list[a]);
				}
			}
			adj.Remove(id);
		}
	}

	private static Dictionary<string, HashSet<string>> CollapseToNodeKeys(
		Dictionary<long, HashSet<long>> stopAdj,
		IReadOnlyDictionary<long, string> enabledStopToNodeKey
	) {
		Dictionary<string, HashSet<string>> nodeAdj = new(StringComparer.Ordinal);
		foreach (var kv in stopAdj) {
			if (!enabledStopToNodeKey.TryGetValue(kv.Key, out string keyA)) continue;
			if (!nodeAdj.TryGetValue(keyA, out HashSet<string> setA)) {
				setA = new HashSet<string>(StringComparer.Ordinal);
				nodeAdj[keyA] = setA;
			}
			foreach (long nb in kv.Value) {
				if (enabledStopToNodeKey.TryGetValue(nb, out string keyB) && keyA != keyB) {
					setA.Add(keyB);
				}
			}
		}
		return nodeAdj;
	}

	private static List<string> CollectCanonicalNodeOrder(
		IReadOnlyList<long> stopIds,
		IReadOnlyDictionary<long, string> enabledStopToNodeKey
	) {
		List<string> keys = new();
		HashSet<string> seen = new(StringComparer.Ordinal);
		for (int i = 0; i < stopIds.Count; i++) {
			if (enabledStopToNodeKey.TryGetValue(stopIds[i], out string key) && seen.Add(key)) {
				keys.Add(key);
			}
		}
		return keys;
	}

	private static void PopulateProjectedResult(
		List<string> canonicalOrder,
		Dictionary<string, HashSet<string>> nodeAdj,
		ProjectedStopGraph result
	) {
		Dictionary<string, int> orderRank = new(canonicalOrder.Count, StringComparer.Ordinal);
		for (int i = 0; i < canonicalOrder.Count; i++) {
			orderRank[canonicalOrder[i]] = i;
		}

		HashSet<(string a, string b)> seenEdges = new();
		foreach (string a in canonicalOrder) {
			if (!nodeAdj.TryGetValue(a, out HashSet<string> neighbors)) continue;
			foreach (string b in neighbors) {
				var pair = string.CompareOrdinal(a, b) < 0 ? (a, b) : (b, a);
				if (seenEdges.Add(pair)) {
					result.Edges.Add(pair);
				}
			}
		}

		HashSet<string> visited = new(StringComparer.Ordinal);
		while (visited.Count < canonicalOrder.Count) {
			string start = PickStartNode(canonicalOrder, nodeAdj, visited);
			if (start == null) break;
			WalkNodeDfs(start, nodeAdj, orderRank, visited, result.NodeKeys);
		}

		result.Looping = HasNodeCycle(canonicalOrder, nodeAdj);
	}

	private static string PickStartNode(
		List<string> canonicalOrder,
		Dictionary<string, HashSet<string>> nodeAdj,
		HashSet<string> visited
	) {
		string fallback = null;
		for (int i = 0; i < canonicalOrder.Count; i++) {
			string key = canonicalOrder[i];
			if (visited.Contains(key)) continue;
			if (fallback == null) fallback = key;
			if (!nodeAdj.TryGetValue(key, out HashSet<string> nbs) || nbs.Count <= 1) return key;
		}
		return fallback;
	}

	private static void WalkNodeDfs(
		string current,
		Dictionary<string, HashSet<string>> nodeAdj,
		Dictionary<string, int> orderRank,
		HashSet<string> visited,
		List<string> destination
	) {
		if (!visited.Add(current)) return;
		destination.Add(current);

		if (!nodeAdj.TryGetValue(current, out HashSet<string> neighbors) || neighbors.Count == 0) return;
		List<string> sorted = new(neighbors);
		sorted.Sort((x, y) => orderRank[x].CompareTo(orderRank[y]));
		for (int i = 0; i < sorted.Count; i++) {
			WalkNodeDfs(sorted[i], nodeAdj, orderRank, visited, destination);
		}
	}

	private static bool HasNodeCycle(List<string> keys, Dictionary<string, HashSet<string>> nodeAdj) {
		HashSet<string> visited = new(StringComparer.Ordinal);
		for (int i = 0; i < keys.Count; i++) {
			string seed = keys[i];
			if (visited.Add(seed) && ComponentHasNodeCycle(seed, nodeAdj, visited)) {
				return true;
			}
		}
		return false;
	}

	private static bool ComponentHasNodeCycle(
		string seed,
		Dictionary<string, HashSet<string>> nodeAdj,
		HashSet<string> visited
	) {
		int vCount = 0;
		int degSum = 0;
		Queue<string> queue = new();
		queue.Enqueue(seed);

		while (queue.Count > 0) {
			string cur = queue.Dequeue();
			vCount++;
			if (!nodeAdj.TryGetValue(cur, out HashSet<string> nbs)) continue;
			degSum += nbs.Count;
			foreach (string nb in nbs) {
				if (!visited.Add(nb)) continue;
				queue.Enqueue(nb);
			}
		}
		return vCount >= 3 && (degSum / 2) >= vCount;
	}
}
