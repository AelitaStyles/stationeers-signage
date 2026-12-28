// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using Signage.Compat;
using Xunit;

namespace Signage.Tests;

public sealed class MonorailRailGraphTests {
	private static MonorailRailSpec StraightRail(long id, bool isStop = false) =>
		new(id, isStop, new List<int> { 0, 1 }, new List<(int, int)> { (0, 1), (1, 0) });

	private static MonorailRailSpec TerminalDock(long id) =>
		new(id, isStop: true, new List<int> { 0 }, new List<(int, int)>());

	/// <summary>Switch with end 0 = stem, end 1 = straight branch, end 2 = diverging branch.</summary>
	private static MonorailRailSpec SwitchRail(long id) =>
		new(id, isStop: false, new List<int> { 0, 1, 2 }, new List<(int, int)> {
			(0, 1), (0, 2), (1, 0), (2, 0)
		});

	[Fact]
	public void BuildIslands_SwitchedPassingSidingFormsSingleIslandWithoutHairpinEdge() {
		// Station A (10) -- SW1 (20) ==[Plat1 (30) / Plat2 (31)]== SW2 (40) -- Station B (50)
		List<MonorailRailSpec> rails = new() {
			StraightRail(10, isStop: true),
			SwitchRail(20),
			StraightRail(30, isStop: true),
			StraightRail(31, isStop: true),
			SwitchRail(40),
			StraightRail(50, isStop: true)
		};
		List<MonorailEndLink> links = new() {
			new(10, 1, 20, 0),
			new(20, 1, 30, 0),
			new(20, 2, 31, 0),
			new(30, 1, 40, 1),
			new(31, 1, 40, 2),
			new(40, 0, 50, 0)
		};

		List<MonorailIsland> islands = MonorailRailGraph.BuildIslands(rails, links);
		Assert.Single(islands);

		MonorailIsland island = islands[0];
		Assert.Equal(10L, island.RouteId);
		Assert.Equal(4, island.OrderedStopIds.Count);
		Assert.Contains((10L, 30L), island.StopEdges);
		Assert.Contains((10L, 31L), island.StopEdges);
		Assert.Contains((30L, 50L), island.StopEdges);
		Assert.Contains((31L, 50L), island.StopEdges);
		// Switches forbid hairpinning directly from Branch 1 into Branch 2.
		Assert.DoesNotContain((30L, 31L), island.StopEdges);

		// Merging Plat1 and Plat2 collapses the parallel siding into a single Transfer node.
		ProjectedStopGraph merged = MonorailRailGraph.ProjectActiveStopGraph(
			island.OrderedStopIds,
			island.StopEdges,
			new Dictionary<long, string> {
				[10L] = "S:10",
				[30L] = "M:Transfer",
				[31L] = "M:Transfer",
				[50L] = "S:50"
			});

		Assert.Equal(new[] { "S:10", "M:Transfer", "S:50" }, merged.NodeKeys);
		Assert.Equal(2, merged.Edges.Count);
		Assert.False(merged.Looping);
	}

	[Fact]
	public void BuildIslands_LoopWithDepotSpurCollapsesCleanlyWhenDepotDisabled() {
		// Loop: A (100) -- B (101) -- C (102) -- SW (103) -- A (100), with Depot (104) on SW branch 2
		List<MonorailRailSpec> rails = new() {
			StraightRail(100, isStop: true),
			StraightRail(101, isStop: true),
			StraightRail(102, isStop: true),
			SwitchRail(103),
			TerminalDock(104)
		};
		List<MonorailEndLink> links = new() {
			new(100, 1, 101, 0),
			new(101, 1, 102, 0),
			new(102, 1, 103, 1),
			new(104, 0, 103, 2),
			new(103, 0, 100, 0)
		};

		List<MonorailIsland> islands = MonorailRailGraph.BuildIslands(rails, links);
		Assert.Single(islands);
		MonorailIsland island = islands[0];
		Assert.Equal(100L, island.RouteId);
		Assert.True(island.Looping);
		Assert.Contains((100L, 101L), island.StopEdges);
		Assert.Contains((101L, 102L), island.StopEdges);
		Assert.Contains((100L, 102L), island.StopEdges);
		Assert.Contains((100L, 104L), island.StopEdges);
		Assert.DoesNotContain((102L, 104L), island.StopEdges);

		// Disabling Depot (104) leaves a clean 3-stop loop without spurious edges.
		ProjectedStopGraph withoutDepot = MonorailRailGraph.ProjectActiveStopGraph(
			island.OrderedStopIds,
			island.StopEdges,
			new Dictionary<long, string> {
				[100L] = "S:100",
				[101L] = "S:101",
				[102L] = "S:102"
			});

		Assert.Equal(3, withoutDepot.NodeKeys.Count);
		Assert.Equal(3, withoutDepot.Edges.Count);
		Assert.True(withoutDepot.Looping);
	}

	[Fact]
	public void BuildIslands_TwoTerminalDocksConnectedThroughRailsFormSingleEdge() {
		List<MonorailRailSpec> rails = new() {
			TerminalDock(200),
			StraightRail(201, isStop: false),
			TerminalDock(202)
		};
		List<MonorailEndLink> links = new() {
			new(200, 0, 201, 0),
			new(201, 1, 202, 0)
		};

		List<MonorailIsland> islands = MonorailRailGraph.BuildIslands(rails, links);
		Assert.Single(islands);
		Assert.Equal(new[] { 200L, 202L }, islands[0].OrderedStopIds);
		Assert.Single(islands[0].StopEdges);
		Assert.Equal((200L, 202L), islands[0].StopEdges[0]);
		Assert.False(islands[0].Looping);
	}

	[Fact]
	public void BuildIslands_SeparateSwitchedNetworksProduceOneIslandPerPhysicalLine() {
		List<MonorailRailSpec> rails = new() {
			// Line 1 (IDs 10..13) with switch spur
			StraightRail(10, isStop: true),
			SwitchRail(11),
			StraightRail(12, isStop: true),
			TerminalDock(13),
			// Line 2 (IDs 50..52)
			StraightRail(50, isStop: true),
			StraightRail(51, isStop: false),
			StraightRail(52, isStop: true),
			// Unstoppable orphan rail piece (no stations) -> ignored
			StraightRail(90, isStop: false)
		};
		List<MonorailEndLink> links = new() {
			new(10, 1, 11, 0),
			new(11, 1, 12, 0),
			new(11, 2, 13, 0),
			new(50, 1, 51, 0),
			new(51, 1, 52, 0)
		};

		List<MonorailIsland> islands = MonorailRailGraph.BuildIslands(rails, links);
		Assert.Equal(2, islands.Count);
		Assert.Equal(10L, islands[0].RouteId);
		Assert.Equal(3, islands[0].OrderedStopIds.Count);
		Assert.Equal(50L, islands[1].RouteId);
		Assert.Equal(2, islands[1].OrderedStopIds.Count);
	}

	[Fact]
	public void ProjectActiveStopGraph_DisablingIntermediateStopKeepsLineConnected() {
		// Linear chain A (1) -- B (2) -- C (3)
		List<long> stops = new() { 1L, 2L, 3L };
		List<(long, long)> edges = new() { (1L, 2L), (2L, 3L) };

		ProjectedStopGraph projected = MonorailRailGraph.ProjectActiveStopGraph(
			stops,
			edges,
			new Dictionary<long, string> {
				[1L] = "S:1",
				[3L] = "S:3"
			});

		Assert.Equal(new[] { "S:1", "S:3" }, projected.NodeKeys);
		Assert.Single(projected.Edges);
		Assert.Equal(("S:1", "S:3"), projected.Edges[0]);
		Assert.False(projected.Looping);
	}

	[Theory]
	[InlineData("Orange Line - Facilities", true, "Orange Line", "Facilities")]
	[InlineData("Orange Line -Spaceport", true, "Orange Line", "Spaceport")]
	[InlineData("Orange Line- Spaceport", true, "Orange Line", "Spaceport")]
	[InlineData("Orange Line \u2013 Spaceport", true, "Orange Line", "Spaceport")]
	[InlineData("Freight - Industrial", true, "Freight", "Industrial")]
	[InlineData("Red Line - Sector A - North", true, "Red Line", "Sector A - North")]
	[InlineData("Mon-o-Rail", false, "", "")]
	[InlineData("Sub-Level 2", false, "", "")]
	[InlineData("Habitat", false, "", "")]
	[InlineData(" - Broken", false, "", "")]
	[InlineData("Broken - ", false, "", "")]
	public void LineNaming_TrySplitLinePrefixParsesExpectedSeparators(
		string raw,
		bool expectedOk,
		string expectedPrefix,
		string expectedStation
	) {
		bool ok = MonorailLineNaming.TrySplitLinePrefix(raw, out string prefix, out string station);
		Assert.Equal(expectedOk, ok);
		Assert.Equal(expectedPrefix, prefix);
		Assert.Equal(expectedStation, station);
	}

	[Fact]
	public void LineNaming_FormatMapStationLabelStripsPrefixOnlyWhenApplicable() {
		Assert.Equal("Facilities", MonorailLineNaming.FormatMapStationLabel("Orange Line - Facilities", "Orange Line", stripAnyPrefix: true));
		Assert.Equal("Spaceport", MonorailLineNaming.FormatMapStationLabel("Ornage Line - Spaceport", "Orange Line", stripAnyPrefix: true));
		Assert.Equal("Hub", MonorailLineNaming.FormatMapStationLabel("North - Hub", "North", stripAnyPrefix: false));
		Assert.Equal("Dock - 1", MonorailLineNaming.FormatMapStationLabel("Dock - 1", "Line 1", stripAnyPrefix: false));
	}

	[Theory]
	[InlineData("Blue Line", true, 0)]
	[InlineData("Grey Shuttle", true, 1)]
	[InlineData("Gray Shuttle", true, 1)]
	[InlineData("Orange Line", true, 3)]
	[InlineData("Red Line", true, 4)]
	[InlineData("Purple Line", true, 11)]
	[InlineData("Freight", false, -1)]
	[InlineData("Redwood Express", false, -1)]
	public void LineNaming_TryGuessColorIndexMatchesWholeColorWords(string lineName, bool expectedOk, int expectedIndex) {
		bool ok = MonorailLineNaming.TryGuessColorIndex(lineName, out int index);
		Assert.Equal(expectedOk, ok);
		if (expectedOk) {
			Assert.Equal(expectedIndex, index);
		}
	}

	[Fact]
	public void LineNaming_ApplyPrefixGroupingSplitsSharedTrackAndMergesSamePrefix() {
		// One shared physical rail island carrying Blue Line (10, 12) and Orange Line (11, 13) interleaved: 10 -- 11 -- 12 -- 13
		List<MonorailRailSpec> rails = new() {
			StraightRail(10, isStop: true),
			StraightRail(11, isStop: true),
			StraightRail(12, isStop: true),
			StraightRail(13, isStop: true),
			// Separate physical island with another Orange Line stop (20)
			TerminalDock(20),
			// Plain unprefixed island with one stray hyphenated stop (30, 31)
			StraightRail(30, isStop: true),
			StraightRail(31, isStop: true)
		};
		List<MonorailEndLink> links = new() {
			new(10, 1, 11, 0),
			new(11, 1, 12, 0),
			new(12, 1, 13, 0),
			new(30, 1, 31, 0)
		};

		List<MonorailIsland> physical = MonorailRailGraph.BuildIslands(rails, links);
		Dictionary<long, string> names = new() {
			[10L] = "Blue Line - Transfer",
			[11L] = "Orange Line - Transfer",
			[12L] = "Blue Line - Habitat",
			[13L] = "Orange Line - Facilities",
			[20L] = "Orange Line - Spaceport",
			[30L] = "Main Base",
			[31L] = "Dock - 1"
		};

		List<MonorailIsland> grouped = MonorailLineNaming.ApplyPrefixGrouping(physical, names);
		Assert.Equal(3, grouped.Count);

		MonorailIsland blue = grouped[0];
		Assert.Equal("Blue Line", blue.LineName);
		Assert.True(blue.HasPrefixName);
		Assert.Equal(new[] { 10L, 12L }, blue.OrderedStopIds);
		Assert.Single(blue.StopEdges);
		Assert.Equal((10L, 12L), blue.StopEdges[0]);

		MonorailIsland orange = grouped[1];
		Assert.Equal("Orange Line", orange.LineName);
		Assert.True(orange.HasPrefixName);
		Assert.Equal(new[] { 11L, 13L, 20L }, orange.OrderedStopIds);
		Assert.Contains((11L, 13L), orange.StopEdges);

		MonorailIsland plain = grouped[2];
		Assert.Equal(string.Empty, plain.LineName);
		Assert.False(plain.HasPrefixName);
		Assert.Equal(30L, plain.RouteId);
	}

	[Fact]
	public void LineNaming_FormatAlternatingTrainSignAlternatesPrefixedNamesAndPreservesPlain() {
		Assert.Equal("Orange Line", MonorailLineNaming.FormatAlternatingTrainSign("Orange Line - Facilities", 0.0f, 3f));
		Assert.Equal("Orange Line", MonorailLineNaming.FormatAlternatingTrainSign("Orange Line - Facilities", 2.9f, 3f));
		Assert.Equal("Facilities", MonorailLineNaming.FormatAlternatingTrainSign("Orange Line - Facilities", 3.0f, 3f));
		Assert.Equal("Facilities", MonorailLineNaming.FormatAlternatingTrainSign("Orange Line - Facilities", 5.9f, 3f));
		Assert.Equal("Orange Line", MonorailLineNaming.FormatAlternatingTrainSign("Orange Line - Facilities", 6.0f, 3f));
		Assert.Equal("Main Hub", MonorailLineNaming.FormatAlternatingTrainSign("Main Hub", 3.5f, 3f));
		Assert.Equal(string.Empty, MonorailLineNaming.FormatAlternatingTrainSign(string.Empty, 3.5f, 3f));
	}
}
