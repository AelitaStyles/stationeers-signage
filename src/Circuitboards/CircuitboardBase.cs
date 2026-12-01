// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using Assets.Scripts;
using Assets.Scripts.Objects.Electrical;
using Assets.Scripts.Objects.Items;
using Assets.Scripts.Objects.Motherboards;
using Signage.Networking;
using Stationeers.UiKit;
using UnityEngine;

namespace Signage.Circuitboards;

/// <summary>
/// Shared base MonoBehaviour for Signage Console circuitboards.
/// Builds WorldSpace live and mode-screw config screens via Stationeers.UiKit so every board
/// scales cleanly across vanilla Consoles, Large Consoles, and Modular Consoles Reloaded.
/// </summary>
public abstract class CircuitboardBase : MonoBehaviour {
	private static readonly ConcurrentDictionary<Motherboard, CircuitboardBase> BoardsByMotherboard = new();

	/// <summary>
	/// Clears the motherboard lookup table on world unload.
	/// </summary>
	internal static void ClearSessionState() => BoardsByMotherboard.Clear();

	public Circuitboard Board { get; private set; }
	public Assets.Scripts.Objects.Electrical.Console HostConsole => Board?.ParentComputer as Assets.Scripts.Objects.Electrical.Console;

	/// <summary>
	/// Thread-safe lookup for background logic, sensor, and thread-update callbacks that must not call GetComponent.
	/// </summary>
	public static bool TryGetForMotherboard(Motherboard motherboard, out CircuitboardBase board) {
		if (motherboard == null) {
			board = null;
			return false;
		}
		return BoardsByMotherboard.TryGetValue(motherboard, out board);
	}

	protected GameObject MainScreenRoot { get; private set; }
	protected RectTransform MainViewport { get; private set; }
	protected ScreenViewportScaler MainScaler { get; private set; }

	protected GameObject ConfigScreenRoot { get; private set; }
	protected RectTransform ConfigViewport { get; private set; }

	protected bool IsNormalMode { get; private set; } = true;
	protected bool ScreensBuilt { get; private set; }

	/// <summary>
	/// Returns true when this circuitboard's live screen is powered, unoccluded, within view range,
	/// and in front of the local player's camera. Used to pause animations and UI polling when unseen.
	/// </summary>
	protected bool IsScreenVisibleToPlayer(float maxDistance = 48f) {
		if (!ScreensBuilt || !IsNormalMode || GameManager.IsBatchMode) return false;
		Assets.Scripts.Objects.Electrical.Console console = HostConsole;
		if (console == null || !console.ShowComputerScreen || console.IsOccluded) return false;

		Camera cam = Camera.main;
		if (cam == null) return false;

		Vector3 toConsole = console.transform.position - cam.transform.position;
		float sqrDist = toConsole.sqrMagnitude;
		if (sqrDist > maxDistance * maxDistance) return false;
		if (sqrDist > 9f && Vector3.Dot(cam.transform.forward, toConsole) < -0.1f) return false;
		return true;
	}

	protected virtual ScreenScaleMode MainScaleMode => ScreenScaleMode.FitReference;
	protected virtual float MainReferenceSize => 400f;
	protected virtual ScreenStyle MainScreenStyle => ScreenStyle.Console;
	protected virtual ScreenStyle ConfigScreenStyle => ScreenStyle.Terminal;

	/// <summary>
	/// Called from Circuitboard.Awake Postfix to replace cloned vanilla screens with UIKit screens.
	/// </summary>
	public void OnCircuitboardAwake(Circuitboard board) {
		Board = board;
		if (Board != null) {
			BoardsByMotherboard[Board] = this;
		}
		if (GameManager.IsBatchMode || Board == null || ScreensBuilt) {
			return;
		}
		ScreensBuilt = true;

		StripClonedVanillaScreens();

		var (mainRoot, mainViewport) = ScreenBuilder.Mount(
			Board, $"{GetType().Name}_Main", MainScreenStyle, MainReferenceSize, MainScaleMode);
		MainScreenRoot = mainRoot;
		MainViewport = mainViewport;
		MainScaler = mainRoot.GetComponent<ScreenViewportScaler>();
		if (MainScaler != null) {
			MainScaler.OnViewportResized += OnViewportSizeChanged;
		}

		var (cfgRoot, cfgViewport) = ScreenBuilder.Mount(
			Board, $"{GetType().Name}_Config", ConfigScreenStyle, referenceSize: 420f, ScreenScaleMode.FitReference);
		ConfigScreenRoot = cfgRoot;
		ConfigViewport = cfgViewport;

		BuildMainScreen(MainViewport);
		BuildConfigScreen(ConfigViewport);

		// Ensure Screens[0] (live) is active and Screens[1] (config) is hidden on startup
		IsNormalMode = true;
		MainScreenRoot.SetActive(true);
		ConfigScreenRoot.SetActive(false);

		OnBoardReady();
	}

	private void StripClonedVanillaScreens() {
		if (Board.Screens != null) {
			for (int i = 0; i < Board.Screens.Count; i++) {
				if (Board.Screens[i] != null) {
					Destroy(Board.Screens[i]);
				}
			}
			Board.Screens.Clear();
		}
		Board.TitleText = null;
		Board.DynamicGrid = null;
		Board.ButtonPrefab = null;
		Board.CreateFilterButton = null;
		Board.ClearFilterButton = null;
		Board._mainScreenButtons?.Clear();
		Board._configScreenButtons?.Clear();
	}

	protected virtual void OnDestroy() {
		if (MainScaler != null) {
			MainScaler.OnViewportResized -= OnViewportSizeChanged;
		}
		if (Board != null) {
			BoardsByMotherboard.TryRemove(Board, out _);
		}
	}

	internal void HandleModeChanged(bool isNormal) {
		IsNormalMode = isNormal;
		if (MainScreenRoot != null) MainScreenRoot.SetActive(isNormal);
		if (ConfigScreenRoot != null) ConfigScreenRoot.SetActive(!isNormal);
		ClearStaleConsoleError();
		OnModeChanged(isNormal);
	}

	private void Start() => ClearStaleConsoleError();

	internal void ClearStaleConsoleError() {
		Assets.Scripts.Objects.Electrical.Console console = HostConsole;
		if (console != null && console.Error != 0) {
			console.CheckStatus();
		}
	}

	protected void BroadcastConfig() {
		if (Board != null) {
			SignageNetwork.SendCircuitboardConfig(this);
		}
	}

	/// <summary>
	/// Builds the live display screen widgets inside <paramref name="viewport"/>.
	/// </summary>
	protected abstract void BuildMainScreen(RectTransform viewport);

	/// <summary>
	/// Builds the mode-screw configuration screen widgets inside <paramref name="viewport"/>.
	/// </summary>
	protected abstract void BuildConfigScreen(RectTransform viewport);

	/// <summary>
	/// Serializes this circuitboard's configuration and snapshot state into a compact payload string.
	/// </summary>
	public abstract string SerializePayload();

	/// <summary>
	/// Restores this circuitboard's state from a payload string produced by <see cref="SerializePayload"/>.
	/// </summary>
	public abstract void DeserializePayload(string payload);

	/// <summary>
	/// Applies a configuration payload received from a multiplayer client on the server.
	/// Override to preserve server-authoritative runtime state (such as IC10 logic overrides).
	/// </summary>
	public virtual void DeserializeClientPayload(string payload) => DeserializePayload(payload);

	/// <summary>
	/// Refreshes live and config UI after state changes from save loading or multiplayer sync.
	/// </summary>
	public virtual void RefreshAfterExternalUpdate() { }
	protected virtual void OnBoardReady() { }
	protected virtual void OnModeChanged(bool isNormal) { }
	protected virtual void OnViewportSizeChanged(Vector2 virtualSize) { }

	/// <summary>
	/// Optional IC10 logic read capability override for the hosting Console.
	/// </summary>
	public virtual bool CanLogicRead(LogicType logicType) => false;

	/// <summary>
	/// Optional IC10 logic write capability override for the hosting Console.
	/// </summary>
	public virtual bool CanLogicWrite(LogicType logicType) => false;

	/// <summary>
	/// Reads a custom IC10 logic value from this circuitboard when <see cref="CanLogicRead"/> returns true.
	/// </summary>
	public virtual double GetLogicValue(LogicType logicType) => 0.0;

	/// <summary>
	/// Writes a custom IC10 logic value to this circuitboard, returning true if handled.
	/// </summary>
	public virtual bool SetLogicValue(LogicType logicType, double value) => false;

	/// <summary>
	/// Invoked when an <see cref="OccupancySensor"/> on the same data network changes trigger state.
	/// </summary>
	public virtual void OnLinkedSensorTriggered(OccupancySensor sensor, bool isTriggered) { }

	/// <summary>
	/// Allocates or resizes a canvas Texture2D to match the current viewport aspect ratio.
	/// </summary>
	protected static Texture2D EnsureCanvasTexture(ref Texture2D texture, Vector2 viewportSize, float minAspect = 0.5f) {
		float aspect = viewportSize.y > 1f ? Mathf.Clamp(viewportSize.x / viewportSize.y, minAspect, 3f) : 1f;
		int texH = Mathf.Clamp(Mathf.RoundToInt(viewportSize.y * 1.4f), 384, 896);
		int texW = Mathf.Clamp(Mathf.RoundToInt(texH * aspect), 384, 1280);

		if (texture == null || texture.width != texW || texture.height != texH) {
			if (texture != null) Destroy(texture);
			texture = new Texture2D(texW, texH, TextureFormat.RGBA32, false) {
				wrapMode = TextureWrapMode.Clamp,
				filterMode = FilterMode.Bilinear
			};
		}
		return texture;
	}
}
