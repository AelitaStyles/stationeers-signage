// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Signage.Compat;
using Signage.Signs;
using Stationeers.ModKit;
using Stationeers.ScreenKit;
using Stationeers.UiKit;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Signage.Circuitboards;

/// <summary>
/// Optional Mon-O-Rail Console circuitboard displaying a London Underground / National Rail-style
/// amber LED "Next Trains" timetable for one or more watched station platforms.
/// </summary>
public sealed class TrainTimetableCircuitboard : CircuitboardBase {
	/// <summary>
	/// Configuration for a single Mon-O-Rail station stop monitored by the timetable board.
	/// </summary>
	public sealed class WatchedStop {
		public long ReferenceId { get; set; }
		public bool Watched { get; set; }
		public string StationName { get; set; } = string.Empty;
		public string PlatformLabel { get; set; } = "Plat 1";
		public int LineColorIndex { get; set; } = TransitPalette.DefaultIndex;
	}

	public string BoardTitle { get; set; } = "NEXT TRAINS";
	public List<WatchedStop> Stops { get; } = new();

	private readonly Dictionary<long, object> _stopJunctions = new();
	private TextMeshProUGUI _headerTitle;
	private TrainTimetableRowList _rowList;
	private TrainTimetableConfigScreen _configScreen;
	private int _maxVisibleRows = 4;

	private float _nextPollTime;
	private const float PollInterval = 0.5f;

	protected override ScreenScaleMode MainScaleMode => ScreenScaleMode.PhysicalDensity;
	protected override float MainReferenceSize => 400f;

	/// <inheritdoc />
	protected override void BuildMainScreen(RectTransform viewport) {
		ScreenBuilder.SetBackdropColor(MainScreenRoot, ScreenTheme.LcdBlack);
		_rowList = new TrainTimetableRowList();
		_headerTitle = _rowList.BuildHeaderAndRows(viewport, BoardTitle);

		RefreshStations();
		RefreshTimetableRows();
	}

	/// <inheritdoc />
	protected override void BuildConfigScreen(RectTransform viewport) {
		_configScreen = new TrainTimetableConfigScreen(this);
		_configScreen.Build(viewport);
	}

	/// <inheritdoc />
	protected override void OnViewportSizeChanged(Vector2 virtualSize) {
		_maxVisibleRows = Mathf.Clamp(Mathf.FloorToInt((virtualSize.y - 80f) / 48f), 3, 10);
		RefreshTimetableRows();
	}

	/// <inheritdoc />
	protected override void OnModeChanged(bool isNormal) {
		if (!isNormal) {
			if (_stopJunctions.Count == 0) {
				RefreshStations();
			}
			_configScreen?.ResetToMain();
		}
	}

	/// <summary>Rescans Mon-O-Rail routes for station stops and broadcasts the updated configuration.</summary>
	internal void RefreshStationsAndBroadcast() {
		RefreshStations();
		BroadcastConfig();
	}

	/// <summary>Updates the timetable board title header and broadcasts the change.</summary>
	internal void SetBoardTitle(string submitted) {
		BoardTitle = string.IsNullOrWhiteSpace(submitted) ? "NEXT TRAINS" : submitted.Trim();
		if (_headerTitle != null) _headerTitle.text = BoardTitle.ToUpperInvariant();
		BroadcastConfig();
	}

	/// <summary>Refreshes displayed arrival rows and broadcasts watched-stop changes to peers.</summary>
	internal void NotifyStopsMutated() {
		RefreshTimetableRows();
		BroadcastConfig();
	}

	private void RefreshStations() {
		List<MonorailTopologyReader.RouteInfo> routes = MonorailTopologyReader.ReadRoutes();
		_stopJunctions.Clear();

		int idx = 0;
		foreach (var route in routes) {
			int routeColor = MonorailLineNaming.TryGuessColorIndex(route.LineName, out int guessed)
				? guessed
				: -1;
			foreach (var stop in route.Stops) {
				if (stop.JunctionObject != null) {
					_stopJunctions[stop.ReferenceId] = stop.JunctionObject;
				}
				if (!Stops.Any(s => s.ReferenceId == stop.ReferenceId)) {
					Stops.Add(new WatchedStop {
						ReferenceId = stop.ReferenceId,
						Watched = Stops.Count == 0,
						StationName = stop.Name,
						PlatformLabel = $"Plat {(idx % 4) + 1}",
						LineColorIndex = routeColor >= 0 ? routeColor : (idx % TransitPalette.Count)
					});
					idx++;
				}
			}
		}
	}

	private void Update() {
		if (!IsScreenVisibleToPlayer()) return;

		_rowList?.Animate(Time.unscaledDeltaTime);

		if (Time.unscaledTime < _nextPollTime) return;
		_nextPollTime = Time.unscaledTime + PollInterval;
		RefreshTimetableRows();
	}

	private void RefreshTimetableRows() {
		if (_rowList == null || !_rowList.IsBuilt) return;
		if (_headerTitle != null) _headerTitle.text = (BoardTitle ?? "NEXT TRAINS").ToUpperInvariant();

		List<WatchedStop> watched = Stops.Where(s => s.Watched).ToList();
		if (watched.Count == 0) {
			_rowList.ShowEmpty("No platforms selected");
			return;
		}

		Dictionary<long, WatchedStop> watchedById = new(watched.Count);
		for (int i = 0; i < watched.Count; i++) {
			watchedById[watched[i].ReferenceId] = watched[i];
		}
		Dictionary<long, object> watchedJunctions = ResolveLiveWatchedJunctions(watched);
		var inbound = MonorailTopologyReader.ReadInboundArrivals(watchedJunctions);
		List<TrainTimetableRowList.ArrivalEntry> arrivals = BuildSortedArrivals(inbound, watchedById);

		_rowList.ApplyArrivals(arrivals, _maxVisibleRows, showPlatformCol: watched.Count > 1);
	}

	private Dictionary<long, object> ResolveLiveWatchedJunctions(List<WatchedStop> watched) {
		Dictionary<long, object> junctions = CollectLiveJunctions(watched);
		// Re-read topology if saved stops haven't resolved their live junction objects yet (e.g. fresh load).
		if (junctions.Count == 0 && watched.Count > 0) {
			RefreshStations();
			junctions = CollectLiveJunctions(watched);
		}
		return junctions;
	}

	private Dictionary<long, object> CollectLiveJunctions(List<WatchedStop> watched) {
		Dictionary<long, object> result = new(watched.Count);
		foreach (long id in watched.Select(w => w.ReferenceId)) {
			if (_stopJunctions.TryGetValue(id, out object junc) && MonorailTopologyReader.IsJunctionAlive(junc)) {
				result[id] = junc;
			}
		}
		return result;
	}

	private static List<TrainTimetableRowList.ArrivalEntry> BuildSortedArrivals(
		List<MonorailTopologyReader.InboundArrivalInfo> inbound,
		Dictionary<long, WatchedStop> watchedById
	) {
		List<TrainTimetableRowList.ArrivalEntry> arrivals = new(inbound.Count);
		foreach (var info in inbound) {
			if (!watchedById.TryGetValue(info.StationReferenceId, out WatchedStop match)) continue;
			arrivals.Add(new TrainTimetableRowList.ArrivalEntry {
				TrainId = info.TrainId,
				StationId = info.StationReferenceId,
				EtaSeconds = info.EtaSeconds,
				IsBoarding = info.IsBoarding,
				TrainName = info.TrainName,
				PlatformLabel = match.PlatformLabel,
				LineColor = TransitPalette.GetColor(match.LineColorIndex)
			});
		}
		arrivals.Sort((a, b) => a.EtaSeconds.CompareTo(b.EtaSeconds));
		return arrivals;
	}

	/// <inheritdoc />
	public override void RefreshAfterExternalUpdate() {
		RefreshStations();
		RefreshTimetableRows();
		_configScreen?.RefreshAfterExternalUpdate(IsNormalMode);
	}

	/// <inheritdoc />
	public override string SerializePayload() =>
		TrainTimetablePayloadCodec.Serialize(BoardTitle, Stops);

	/// <inheritdoc />
	public override void DeserializePayload(string payload) {
		if (TrainTimetablePayloadCodec.TryDeserialize(payload, Stops, out string title)) {
			BoardTitle = title;
		}
	}
}

/// <summary>Serialises and deserialises <see cref="TrainTimetableCircuitboard"/> payloads.</summary>
internal static class TrainTimetablePayloadCodec {
	private const int MaxStops = 256;
	private const int MaxLabelLength = 64;

	/// <summary>Encodes the timetable title and watched stops into a <c>TTBL1</c> payload string.</summary>
	internal static string Serialize(string boardTitle, List<TrainTimetableCircuitboard.WatchedStop> stops) {
		StringBuilder sb = new();
		sb.Append("TTBL1|").Append(PayloadEncoding.Encode(boardTitle ?? "NEXT TRAINS")).Append('|');
		for (int i = 0; i < stops.Count; i++) {
			if (i > 0) sb.Append(';');
			var s = stops[i];
			sb.Append(s.ReferenceId).Append(':').Append(s.Watched ? '1' : '0').Append(':').Append(s.LineColorIndex).Append(':')
				.Append(PayloadEncoding.Encode(s.StationName)).Append(':')
				.Append(PayloadEncoding.Encode(s.PlatformLabel ?? "Plat 1"));
		}
		return sb.ToString();
	}

	/// <summary>Decodes a <c>TTBL1</c> payload string into <paramref name="stops"/> and <paramref name="boardTitle"/>.</summary>
	internal static bool TryDeserialize(string payload, List<TrainTimetableCircuitboard.WatchedStop> stops, out string boardTitle) {
		boardTitle = "NEXT TRAINS";
		if (string.IsNullOrEmpty(payload)) return false;
		string[] parts = payload.Split('|');
		if (parts.Length < 3 || parts[0] != "TTBL1") return false;

		boardTitle = Clamp(PayloadEncoding.Decode(parts[1], "NEXT TRAINS"));
		stops.Clear();
		if (string.IsNullOrEmpty(parts[2])) return true;

		HashSet<long> seenIds = new();
		foreach (string tok in parts[2].Split(';')) {
			if (stops.Count >= MaxStops) break;
			if (TryParseStop(tok, seenIds, out TrainTimetableCircuitboard.WatchedStop stop)) {
				stops.Add(stop);
			}
		}
		return true;
	}

	private static bool TryParseStop(string tok, HashSet<long> seenIds, out TrainTimetableCircuitboard.WatchedStop stop) {
		stop = null;
		string[] f = tok.Split(':');
		if (f.Length < 5
			|| !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long sid)
			|| !seenIds.Add(sid)) {
			return false;
		}
		if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int col)
			|| !TransitPalette.IsValid(col)) {
			col = TransitPalette.DefaultIndex;
		}
		stop = new TrainTimetableCircuitboard.WatchedStop {
			ReferenceId = sid,
			Watched = f[1] == "1",
			LineColorIndex = col,
			StationName = Clamp(PayloadEncoding.Decode(f[3])),
			PlatformLabel = Clamp(PayloadEncoding.Decode(f[4], "Plat 1"))
		};
		return true;
	}

	private static string Clamp(string value) =>
		!string.IsNullOrEmpty(value) && value.Length > MaxLabelLength ? value.Substring(0, MaxLabelLength) : (value ?? string.Empty);
}
