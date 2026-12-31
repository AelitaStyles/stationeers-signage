// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Stationeers.PrefabKit;
using UnityEngine;

namespace Signage.Icons;

/// <summary>
/// Lazy-loading registry for embedded monochrome sign icons, picker thumbnails, and arrows.
/// </summary>
public static partial class IconRegistry {
	/// <summary>Namespace prefix used by Signage's built-in icons.</summary>
	public const string BuiltinPrefix = "signage:";

	/// <summary>Canonical key for the built-in line-badge circle icon.</summary>
	public const string CircleKey = "signage:Circle";

	/// <summary>Canonical key for the built-in running-person exit icon (mirrored horizontally on left arrows).</summary>
	public const string IsoE001Key = "signage:IsoE001";

	/// <summary>Canonical key for the default warning icon.</summary>
	public const string IsoW001Key = "signage:IsoW001";

	/// <summary>Canonical key for the information emblem icon.</summary>
	public const string InfoKey = "signage:Info";

	/// <summary>Canonical key for the passenger monorail emblem icon.</summary>
	public const string MonorailPassengerKey = "signage:MonorailPassenger";

	/// <summary>Maximum allowed length of an icon key.</summary>
	public const int MaxKeyLength = 96;

	public static readonly SignIconId[] AllIcons = (SignIconId[])Enum.GetValues(typeof(SignIconId));
	public static readonly ArrowDirection[] AllArrows = (ArrowDirection[])Enum.GetValues(typeof(ArrowDirection));

	private const string EmbeddedIconResourcePrefix = "Signage.Assets.Icons.";
	private const string IconFilePrefix = "Icon_";
	private const string ArrowFilePrefix = "Arrow_";

	/// <summary>Metadata and embedded resource location for one built-in Signage icon.</summary>
	private sealed class BuiltinIconEntry {
		public string ResourceName;
		public bool IsProceduralCircle;
		public string Label;
		public string Keywords;
	}

	/// <summary>Raw PNG payload and search metadata for a mod-registered custom icon.</summary>
	private sealed class CustomIconEntry {
		public byte[] PngBytes;
		public string Label;
		public string Keywords;
	}

	// Legacy v1.x SignIconId <-> string key migration tables (used for old saves and IC10 numeric Setting values).
	private static readonly Dictionary<SignIconId, string> LegacyKeysById = new();
	private static readonly Dictionary<string, SignIconId> LegacyIdsByKey = new(StringComparer.Ordinal);
	private static readonly List<string> LegacyKeyOrder = new();

	// Unified built-in icon registry (auto-discovered from Assets/Icons/*.png plus procedural CircleKey).
	private static readonly Dictionary<string, BuiltinIconEntry> BuiltinIcons = new(StringComparer.Ordinal);
	private static readonly List<string> BuiltinKeyOrder = new();
	private static readonly Dictionary<string, Texture2D> BuiltinIconTextures = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, Texture2D> BuiltinPickerThumbnails = new(StringComparer.Ordinal);

	private static readonly Dictionary<string, CustomIconEntry> CustomIcons = new(StringComparer.Ordinal);
	private static readonly List<string> CustomKeyOrder = new();
	private static readonly Dictionary<string, Texture2D> CustomIconTextures = new(StringComparer.Ordinal);
	private static readonly Dictionary<string, Texture2D> CustomPickerThumbnails = new(StringComparer.Ordinal);

	private static readonly Dictionary<ArrowDirection, string> ArrowResourceNames = new();
	private static readonly Dictionary<ArrowDirection, Texture2D> ArrowTextures = new();
	private static Assembly _assembly;
	private static string[] _allResources;
	private static bool _initialized;

	static IconRegistry() {
		foreach (SignIconId id in AllIcons) {
			if (id == SignIconId.None) {
				LegacyKeysById[id] = string.Empty;
				continue;
			}
			string key = BuiltinPrefix + id;
			LegacyKeysById[id] = key;
			LegacyIdsByKey[key] = id;
			LegacyKeyOrder.Add(key);
		}
	}

	/// <summary>Migrates a legacy <see cref="SignIconId"/> to its canonical string key (empty string for <see cref="SignIconId.None"/>).</summary>
	public static string ToKey(SignIconId id) =>
		LegacyKeysById.TryGetValue(id, out string key) ? key : string.Empty;

	/// <summary>Migrates a legacy v1.x integer <see cref="SignIconId"/> to its canonical string key.</summary>
	public static string FromLegacyId(int legacyId) =>
		legacyId > 0 && Enum.IsDefined(typeof(SignIconId), legacyId) ? ToKey((SignIconId)legacyId) : string.Empty;

	/// <summary>Resolves the legacy numeric <see cref="SignIconId"/> for a canonical key (used by IC10 numeric Setting readback).</summary>
	public static bool TryGetBuiltinId(string key, out SignIconId id) {
		if (!string.IsNullOrEmpty(key) && LegacyIdsByKey.TryGetValue(key, out id)) {
			return true;
		}
		id = SignIconId.None;
		return false;
	}

	/// <summary>
	/// Validates and normalises an icon key. Returns empty string for blank or malformed keys.
	/// Unknown syntactically valid custom keys (<c>namespace:name</c>) are preserved so saves
	/// survive temporary removal of an icon-pack mod without losing data.
	/// </summary>
	public static string SanitizeKey(string raw) {
		if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

		string trimmed = raw.Trim();
		if (trimmed.Length > MaxKeyLength) {
			trimmed = trimmed.Substring(0, MaxKeyLength);
		}
		if (LegacyIdsByKey.ContainsKey(trimmed)) {
			return trimmed;
		}

		int colon = trimmed.IndexOf(':');
		if (colon <= 0 || colon >= trimmed.Length - 1 || HasDisallowedKeyChar(trimmed)) {
			return string.Empty;
		}
		return trimmed;
	}

	private static bool HasDisallowedKeyChar(string value) {
		for (int i = 0; i < value.Length; i++) {
			char c = value[i];
			if (char.IsControl(c) || c == '|' || c == ',' || char.IsWhiteSpace(c)) {
				return true;
			}
		}
		return false;
	}

	/// <summary>Returns <c>true</c> if <paramref name="key"/> is currently registered (built-in or custom).</summary>
	public static bool HasIcon(string key) {
		if (string.IsNullOrEmpty(key)) return false;
		Initialize();
		return BuiltinIcons.ContainsKey(key) || CustomIcons.ContainsKey(key);
	}

	/// <summary>Total count of registered icons (built-in plus custom, excluding None).</summary>
	public static int TotalIconCount {
		get {
			Initialize();
			return BuiltinKeyOrder.Count + CustomKeyOrder.Count;
		}
	}

	/// <summary>Enumerates all registered icon keys (built-in first, then custom mod icons).</summary>
	public static IReadOnlyList<string> GetAllIconKeys() {
		Initialize();
		if (CustomKeyOrder.Count == 0) {
			return BuiltinKeyOrder;
		}
		List<string> combined = new(BuiltinKeyOrder.Count + CustomKeyOrder.Count);
		combined.AddRange(BuiltinKeyOrder);
		combined.AddRange(CustomKeyOrder);
		return combined;
	}

	/// <summary>
	/// Registers a custom monochrome icon from PNG bytes under a namespaced key (e.g. <c>"mymod:reactor"</c>).
	/// Safe to call on headless servers (decoding is deferred until rendered on a client).
	/// </summary>
	public static bool RegisterCustomIcon(string key, byte[] pngBytes, string displayLabel, string searchText = null) {
		string cleanKey = SanitizeKey(key);
		if (!IsValidCustomRegistration(cleanKey, pngBytes)) {
			return false;
		}

		string label = string.IsNullOrWhiteSpace(displayLabel)
			? cleanKey.Substring(cleanKey.IndexOf(':') + 1)
			: displayLabel.Trim();
		string keywords = string.IsNullOrWhiteSpace(searchText)
			? $"{label} {cleanKey}".ToLowerInvariant()
			: $"{label} {searchText} {cleanKey}".ToLowerInvariant();

		byte[] copy = new byte[pngBytes.Length];
		Buffer.BlockCopy(pngBytes, 0, copy, 0, pngBytes.Length);

		if (!CustomIcons.ContainsKey(cleanKey)) {
			CustomKeyOrder.Add(cleanKey);
		}
		CustomIcons[cleanKey] = new CustomIconEntry {
			PngBytes = copy,
			Label = label,
			Keywords = keywords
		};

		InvalidateCustomCache(cleanKey);
		return true;
	}

	/// <summary>
	/// Registers a custom monochrome icon from an existing <see cref="Texture2D"/>.
	/// </summary>
	public static bool RegisterCustomIcon(string key, Texture2D texture, string displayLabel, string searchText = null) {
		byte[] png = IconTextureLoader.EncodeTextureToPng(texture);
		return png.Length > 0 && RegisterCustomIcon(key, png, displayLabel, searchText);
	}

	private static bool IsValidCustomRegistration(string cleanKey, byte[] pngBytes) =>
		!string.IsNullOrEmpty(cleanKey)
		&& !cleanKey.StartsWith(BuiltinPrefix, StringComparison.OrdinalIgnoreCase)
		&& pngBytes != null
		&& pngBytes.Length > 0;

	private static void InvalidateCustomCache(string key) {
		if (CustomIconTextures.TryGetValue(key, out Texture2D oldTex) && oldTex != null) {
			UnityEngine.Object.Destroy(oldTex);
		}
		CustomIconTextures.Remove(key);
		if (CustomPickerThumbnails.TryGetValue(key, out Texture2D oldThumb) && oldThumb != null) {
			UnityEngine.Object.Destroy(oldThumb);
		}
		CustomPickerThumbnails.Remove(key);
	}

	/// <summary>
	/// Indexes all embedded icon and arrow resources automatically; PNG decoding is deferred lazily per icon on first use.
	/// </summary>
	public static void Initialize() {
		if (_initialized) {
			return;
		}
		_initialized = true;

		_assembly = typeof(IconRegistry).Assembly;
		_allResources = _assembly.GetManifestResourceNames();

		foreach (ArrowDirection dir in AllArrows) {
			if (dir == ArrowDirection.None) {
				continue;
			}
			string match = FindResource(_allResources, $"Arrow_{dir}.png");
			if (match != null) {
				ArrowResourceNames[dir] = match;
			}
		}

		DiscoverEmbeddedIcons();
	}

	private static void DiscoverEmbeddedIcons() {
		BuiltinIcons.Clear();
		BuiltinKeyOrder.Clear();

		// Register the procedural transit line-badge circle icon.
		(string circleLabel, string circleKeywords) = ResolveBuiltinMetadata(CircleKey, "Circle");
		BuiltinIcons[CircleKey] = new BuiltinIconEntry {
			IsProceduralCircle = true,
			Label = circleLabel,
			Keywords = circleKeywords
		};

		List<string> extraKeys = DiscoverResourceIcons();
		BuildOrderedBuiltinKeyList(extraKeys);
	}

	private static List<string> DiscoverResourceIcons() {
		List<string> extraKeys = new();
		if (_allResources == null || _allResources.Length == 0) {
			return extraKeys;
		}

		string[] sorted = new string[_allResources.Length];
		Array.Copy(_allResources, sorted, _allResources.Length);
		Array.Sort(sorted, StringComparer.OrdinalIgnoreCase);

		for (int i = 0; i < sorted.Length; i++) {
			TryRegisterEmbeddedResourceIcon(sorted[i], extraKeys);
		}
		return extraKeys;
	}

	private static void TryRegisterEmbeddedResourceIcon(string resourceName, List<string> extraKeys) {
		if (!resourceName.StartsWith(EmbeddedIconResourcePrefix, StringComparison.OrdinalIgnoreCase)
			|| !resourceName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
			return;
		}

		string fileName = resourceName.Substring(EmbeddedIconResourcePrefix.Length);
		if (fileName.StartsWith(ArrowFilePrefix, StringComparison.OrdinalIgnoreCase)) {
			return;
		}

		string stem = ExtractIconStem(fileName);
		if (string.IsNullOrWhiteSpace(stem)) return;

		string key = SanitizeKey(BuiltinPrefix + ReplaceDisallowedKeyChars(stem));
		if (string.IsNullOrEmpty(key) || BuiltinIcons.ContainsKey(key)) {
			return;
		}

		(string label, string keywords) = ResolveBuiltinMetadata(key, stem);
		BuiltinIcons[key] = new BuiltinIconEntry {
			ResourceName = resourceName,
			Label = label,
			Keywords = keywords
		};

		if (!LegacyIdsByKey.ContainsKey(key)) {
			extraKeys.Add(key);
		}
	}

	private static string ExtractIconStem(string fileName) {
		string stem = Path.GetFileNameWithoutExtension(fileName);
		return stem.StartsWith(IconFilePrefix, StringComparison.OrdinalIgnoreCase)
			? stem.Substring(IconFilePrefix.Length)
			: stem;
	}

	private static string ReplaceDisallowedKeyChars(string stem) {
		StringBuilder clean = new(stem.Length);
		for (int i = 0; i < stem.Length; i++) {
			char ch = stem[i];
			clean.Append(char.IsControl(ch) || ch == '|' || ch == ',' || char.IsWhiteSpace(ch) ? '_' : ch);
		}
		return clean.ToString();
	}

	private static void BuildOrderedBuiltinKeyList(List<string> extraKeys) {
		// Preserve curated ordering for catalogued icons, then append any newly added icons alphabetically.
		for (int i = 0; i < LegacyKeyOrder.Count; i++) {
			string key = LegacyKeyOrder[i];
			if (BuiltinIcons.ContainsKey(key)) {
				BuiltinKeyOrder.Add(key);
			}
		}
		for (int i = 0; i < extraKeys.Count; i++) {
			BuiltinKeyOrder.Add(extraKeys[i]);
		}
	}

	private static (string Label, string Keywords) ResolveBuiltinMetadata(string key, string stem) {
		if (LegacyIdsByKey.TryGetValue(key, out SignIconId legacyId) && IconCatalog.TryGetValue(legacyId, out var curated)) {
			return curated;
		}
		string label = FormatAutoIconLabel(stem);
		string keywords = $"{label} {stem} {key}".ToLowerInvariant();
		return (label, keywords);
	}

	private static string FormatAutoIconLabel(string stem) {
		if (string.IsNullOrWhiteSpace(stem)) return string.Empty;

		StringBuilder sb = new(stem.Length + 8);
		bool startOfWord = true;
		for (int i = 0; i < stem.Length; i++) {
			char ch = stem[i];
			if (IsLabelSeparator(ch)) {
				AppendSeparatorSpace(sb);
				startOfWord = true;
				continue;
			}

			if (!startOfWord && IsCamelCaseBoundary(stem, i)) {
				sb.Append(' ');
				startOfWord = true;
			}

			sb.Append(startOfWord ? char.ToUpperInvariant(ch) : ch);
			startOfWord = false;
		}

		return sb.ToString().Trim();
	}

	private static bool IsLabelSeparator(char ch) => ch == '_' || ch == '-' || char.IsWhiteSpace(ch);

	private static void AppendSeparatorSpace(StringBuilder sb) {
		if (sb.Length > 0 && sb[sb.Length - 1] != ' ') {
			sb.Append(' ');
		}
	}

	private static bool IsCamelCaseBoundary(string stem, int index) {
		if (index <= 0 || !char.IsUpper(stem[index])) return false;
		char prev = stem[index - 1];
		if (char.IsLower(prev) || char.IsDigit(prev)) return true;
		return char.IsUpper(prev) && index + 1 < stem.Length && char.IsLower(stem[index + 1]);
	}

	/// <summary>
	/// Destroys all lazily decoded icon, thumbnail, and arrow textures on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		PrefabCacheCleanup.DestroyAndClear(BuiltinIconTextures);
		PrefabCacheCleanup.DestroyAndClear(BuiltinPickerThumbnails);
		PrefabCacheCleanup.DestroyAndClear(ArrowTextures);
		PrefabCacheCleanup.DestroyAndClear(CustomIconTextures);
		PrefabCacheCleanup.DestroyAndClear(CustomPickerThumbnails);
	}

	private static readonly Dictionary<SignIconId, (string Label, string Keywords)> IconCatalog = new() {
		[SignIconId.Airlock] = ("Airlock", "airlock cycle pressure door"),
		[SignIconId.Battery] = ("Battery", "battery cell charge power"),
		[SignIconId.Storage] = ("Storage", "storage warehouse crates cargo"),
		[SignIconId.Food] = ("Food", "food rations kitchen hydroponics eat"),
		[SignIconId.Workshop] = ("Workshop", "workshop tools fabricator autolathe repair"),
		[SignIconId.Info] = ("Info", "info information help"),
		[SignIconId.Recycle] = ("Recycle", "recycle waste scrap centrifuge"),
		[SignIconId.EvaSuit] = ("EVA Suit", "eva suit helmet space hardsuit"),
		[SignIconId.Circle] = ("Line Circle", "line circle transit station badge monorail"),

		// ISO 7010 Emergency & Safe Condition (E*)
		[SignIconId.IsoE001] = ("Emergency Exit", "emergency exit e001 escape door running"),
		[SignIconId.IsoE003] = ("First Aid", "first aid e003 medical medbay cross"),
		[SignIconId.IsoE007] = ("Assembly Point", "assembly point e007 muster gather shelter"),
		[SignIconId.IsoE015] = ("Drinking Water", "drinking water e015 potable tap h2o"),
		[SignIconId.IsoE020] = ("Emergency Stop", "emergency stop e020 estop button halt cutoff"),
		[SignIconId.IsoE021] = ("Protection Shelter", "protection shelter e021 storm bunker safe room"),
		[SignIconId.IsoE029] = ("Escape Breathing Device", "escape breathing device e029 emergency air mask eva oxygen"),
		[SignIconId.IsoE031] = ("General Alarm", "general alarm e031 alert klaxon siren"),
		[SignIconId.IsoE049] = ("Signal Flare", "flare e049 rocket signal emergency"),
		[SignIconId.IsoE059] = ("Escape Ladder", "escape ladder e059 climb shaft"),
		[SignIconId.IsoE074] = ("Emergency Rations", "emergency rations e074 food water supplies"),

		// ISO 7010 Fire Safety (F*)
		[SignIconId.IsoF001] = ("Fire Extinguisher", "fire extinguisher f001 flame safety"),
		[SignIconId.IsoF005] = ("Fire Alarm", "fire alarm f005 call point button"),
		[SignIconId.IsoF014] = ("Fire Suppression Release", "remote release f014 suppression vent halon fire"),

		// ISO 7010 Mandatory Action (M*)
		[SignIconId.IsoM001] = ("Mandatory Action", "mandatory action m001 required exclamation"),
		[SignIconId.IsoM011] = ("Wash Hands", "wash hands m011 hygiene clean decon"),
		[SignIconId.IsoM014] = ("Wear Helmet", "wear helmet m014 head protection eva hardsuit"),
		[SignIconId.IsoM015] = ("Wear High-Vis", "wear high vis m015 jumpsuit clothing visibility"),
		[SignIconId.IsoM017] = ("Wear Respirator", "wear respirator m017 mask filter air"),
		[SignIconId.IsoM024] = ("Use Walkway", "use walkway m024 path corridor pedestrian"),
		[SignIconId.IsoM028] = ("Keep Locked", "keep locked m028 lock security padlock"),
		[SignIconId.IsoM030] = ("Use Waste Bin", "use waste bin m030 trash litter disposal recycler"),
		[SignIconId.IsoM037] = ("Secure Hatch", "secure hatch m037 close door airlock rocket crew"),
		[SignIconId.IsoM047] = ("Use Breathing Gear", "use scba breathing equipment m047 eva suit tank oxygen"),

		// ISO 7010 Prohibition (P*)
		[SignIconId.IsoP001] = ("Prohibited", "prohibited p001 forbidden no stop"),
		[SignIconId.IsoP003] = ("No Open Flame", "no open flame p003 no fire volatiles ignition"),
		[SignIconId.IsoP004] = ("No Pedestrians", "no pedestrians p004 no walking rover rail bay"),
		[SignIconId.IsoP005] = ("Non-Potable Water", "non potable water p005 no drinking waste water"),
		[SignIconId.IsoP020] = ("No Lift in Fire", "no lift elevator in fire p020"),
		[SignIconId.IsoP022] = ("No Food or Drink", "no food or drink p022 no eating"),
		[SignIconId.IsoP023] = ("Do Not Obstruct", "do not obstruct p023 keep clear airlock door"),
		[SignIconId.IsoP024] = ("Do Not Step Here", "do not step p024 keep off floor"),
		[SignIconId.IsoP031] = ("Do Not Operate", "do not operate p031 lockout tagout switch off"),
		[SignIconId.IsoP048] = ("No Running", "no running p048 slow low gravity"),
		[SignIconId.IsoP071] = ("Do Not Cross Barrier", "do not cross barrier p071 restricted rail"),
		[SignIconId.IsoP072] = ("No Jumping Down", "no jumping down p072 low gravity drop"),
		[SignIconId.IsoP080] = ("No Unauthorised Access", "no unauthorised unauthorized access p080 restricted staff"),

		// ISO 7010 Warning (W*)
		[SignIconId.IsoW001] = ("Warning: General", "warning general w001 caution alert"),
		[SignIconId.IsoW002] = ("Warning: Explosive", "warning explosive w002 volatiles boom blast"),
		[SignIconId.IsoW003] = ("Warning: Radiation", "warning radiation w003 radioactive nuclear uranium"),
		[SignIconId.IsoW007] = ("Warning: Trip Hazard", "warning trip stumble hazard w007 floor"),
		[SignIconId.IsoW008] = ("Warning: Drop / Fall", "warning fall drop hazard w008 edge pit"),
		[SignIconId.IsoW009] = ("Warning: Biohazard", "warning biohazard w009 biological"),
		[SignIconId.IsoW010] = ("Warning: Low Temperature", "warning low temperature cold cryo freeze w010"),
		[SignIconId.IsoW012] = ("Warning: High Voltage", "warning high voltage electric shock power w012"),
		[SignIconId.IsoW016] = ("Warning: Toxic", "warning toxic poison skull pollutant w016"),
		[SignIconId.IsoW018] = ("Warning: Remote Start", "warning remote start automatic machinery ic10 w018"),
		[SignIconId.IsoW020] = ("Warning: Low Headroom", "warning overhead obstacle low headroom w020"),
		[SignIconId.IsoW021] = ("Warning: Flammable", "warning flammable combustible fire volatiles w021"),
		[SignIconId.IsoW026] = ("Warning: Battery Charging", "warning battery charging power w026"),
		[SignIconId.IsoW029] = ("Warning: Gas Cylinders", "warning pressurized pressurised gas cylinders tank atmos w029"),
		[SignIconId.IsoW041] = ("Warning: Breathing Hazard", "warning breathing hazard asphyxiation toxic air vacuum w041"),
		[SignIconId.IsoW070] = ("Warning: Step Down", "warning step down drop w070"),
		[SignIconId.IsoW071] = ("Warning: Health Hazard", "warning health hazard chemical w071"),
		[SignIconId.IsoW079] = ("Warning: Hot Content", "warning hot content furnace thermal heat w079"),
		[SignIconId.IsoW080] = ("Warning: Hot Steam", "warning hot steam vapor vapour pipe vent w080"),

		// Bare monochrome ISO inner symbols
		[SignIconId.BareToxic] = ("Toxic / Skull", "toxic poison skull death pollutant w016 bare"),
		[SignIconId.BareTrash] = ("Waste / Disposal", "trash bin waste disposal recycle m030 pf027 bare"),

		// ISO 7001 Public Information Symbols
		[SignIconId.IsoBp003] = ("Queue / Single File", "queue line up single file wait bp003"),
		[SignIconId.IsoBp008] = ("Surveillance / CCTV", "surveillance cctv security camera monitor bp008"),
		[SignIconId.IsoCf002] = ("Café / Refreshments", "cafe coffee tea refreshments cup mug breakroom cf002"),
		[SignIconId.IsoCf003] = ("Crew Quarters / Hotel", "quarters hotel accommodation bed sleep hab crew dorm cf003"),
		[SignIconId.IsoCf005] = ("ATM / Credits", "atm cash money credits bank pay cf005"),
		[SignIconId.IsoCf006] = ("Shop / Trading", "shop store shopping market trade trader cf006"),
		[SignIconId.IsoCf007] = ("Pharmacy", "pharmacy pills medicine medbay chem drug cf007"),
		[SignIconId.IsoCf008] = ("Bar / Lounge", "bar pub drink cocktail lounge tavern cf008"),
		[SignIconId.IsoCf010] = ("Conference / Briefing", "conference meeting briefing room table cf010"),
		[SignIconId.IsoCf020] = ("Vending Machine", "vending snack machine food drink cf020"),
		[SignIconId.IsoPf002] = ("Hospital / Medbay", "hospital medbay clinic sickbay medical bed pf002"),
		[SignIconId.IsoPf003] = ("Toilets", "toilets bathroom wc restroom loo pf003"),
		[SignIconId.IsoPf008] = ("Reception / Check-In", "reception check in desk lobby front pf008"),
		[SignIconId.IsoPf010] = ("Tickets", "tickets pass transit monorail station pf010"),
		[SignIconId.IsoPf014] = ("Waiting Area / Lounge", "waiting area lounge seating rest lobby pf014"),
		[SignIconId.IsoPf019] = ("Lift / Elevator", "lift elevator vertical floor pf019"),
		[SignIconId.IsoPf021] = ("Stairs", "stairs steps staircase floor pf021"),
		[SignIconId.IsoPf025] = ("Shower", "shower decon wash hygiene bathroom pf025"),
		[SignIconId.IsoPf037] = ("Library", "library books reading study archive pf037"),
		[SignIconId.IsoPf054] = ("Museum", "museum gallery display exhibit cosy pf054"),
		[SignIconId.IsoPf077] = ("Water Fountain", "water fountain drinking tap h2o pf077"),
		[SignIconId.IsoPf078] = ("Goods / Cargo Lift", "goods cargo freight lift elevator warehouse pf078"),
		[SignIconId.IsoSa004] = ("Gym / Sports Hall", "gym sports hall rec recreation fitness sa004"),
		[SignIconId.IsoTc001] = ("Observation / Viewpoint", "viewpoint panorama observation deck telescope vista tc001"),
		[SignIconId.IsoTc018] = ("Planetarium / Observatory", "planetarium observatory stars space dome astronomy tc018"),
		[SignIconId.IsoTf019] = ("Customs / Passport Control", "passport customs immigration control border checkpoint tf019"),
		[SignIconId.IsoTf037] = ("Security Check", "security check gate scanner checkpoint airlock tf037"),
		[SignIconId.IsoTf044] = ("Rover / EV Charging", "rover ev electric vehicle charging station battery garage tf044"),
		[SignIconId.IsoPf020] = ("Escalator", "escalator moving stairs lift floor pf020"),
		[SignIconId.IsoPf032] = ("Moving Walkway", "moving walkway travelator corridor conveyor pf032"),

		// Stationeers Base Systems & Vehicles
		[SignIconId.Solar] = ("Solar Power", "solar panel farm power energy sun"),
		[SignIconId.Wind] = ("Wind Power", "wind turbine power energy storm"),
		[SignIconId.Generator] = ("Generator", "generator engine power solid fuel gas turbine"),
		[SignIconId.Foundry] = ("Foundry / Smelting", "foundry furnace smelting metallurgy alloys factory"),
		[SignIconId.Ingots] = ("Ingots / Metals", "ingots bars metals alloys storage smelter"),
		[SignIconId.Mine] = ("Mine / Drilling", "mine mining pickaxe drill ore quarry deep miner"),
		[SignIconId.Factory] = ("Factory / Industry", "factory industry plant production fabrication manufacturing ore processing"),
		[SignIconId.LaunchTower] = ("Launch Tower", "launch tower rocket pad silo space"),
		[SignIconId.Atmospherics] = ("Atmospherics / HVAC", "atmospherics atmos hvac fan ventilation filtration air"),
		[SignIconId.PipeValve] = ("Pipes / Valves", "pipe valve gas liquid plumbing manifold"),
		[SignIconId.WaterTreatment] = ("Water Treatment", "water treatment pump ice melter filtration h2o"),
		[SignIconId.BlastDoor] = ("Blast Door", "blast door shutter bulkhead heavy airlock"),
		[SignIconId.Lockers] = ("Lockers / Suit Storage", "lockers suit storage eva gear changing room"),
		[SignIconId.VehicleBay] = ("Vehicle Bay / Garage", "vehicle bay garage hangar rover parking"),
		[SignIconId.LogicChip] = ("IC10 / Logic / Server", "ic10 logic chip computer server rack automation cpu"),
		[SignIconId.MonorailPassenger] = ("Monorail (Passenger)", "monorail passenger train transit station rail"),
		[SignIconId.MonorailCargo] = ("Monorail (Cargo)", "monorail cargo freight train transit logistics rail"),
		[SignIconId.Shuttle] = ("Shuttle Bay", "shuttle lander bay hangar pad trader"),
		[SignIconId.Rover] = ("Rover", "rover buggy vehicle bay garage"),
		[SignIconId.CargoRover] = ("Cargo Rover", "cargo rover 6x6 truck vehicle bay garage"),
		[SignIconId.Bike] = ("Mars Bike", "bike motorcycle mars vehicle bay garage"),

		// Stationeers Gases, Elements & Alloys
		[SignIconId.ChemO2] = ("Oxygen (O2)", "oxygen o2 gas tank atmos chemical"),
		[SignIconId.ChemN2] = ("Nitrogen (N2)", "nitrogen n2 gas tank atmos chemical"),
		[SignIconId.ChemCO2] = ("Carbon Dioxide (CO2)", "carbon dioxide co2 gas tank atmos plants chemical"),
		[SignIconId.ChemH2] = ("Volatiles / Hydrogen (H2)", "hydrogen volatiles h2 vol fuel gas tank chemical"),
		[SignIconId.ChemN2O] = ("Nitrous Oxide (N2O)", "nitrous oxide n2o nos nos2 gas tank fuel chemical"),
		[SignIconId.ChemH2O] = ("Water (H2O)", "water steam h2o liquid ice tank chemical"),
		[SignIconId.ChemX] = ("Pollutant (X)", "pollutant x pol waste gas tank chemical"),
		[SignIconId.ChemFe] = ("Iron (Fe)", "iron fe ore ingot metal storage chemical"),
		[SignIconId.ChemCu] = ("Copper (Cu)", "copper cu ore ingot metal storage chemical"),
		[SignIconId.ChemAu] = ("Gold (Au)", "gold au ore ingot metal storage chemical"),
		[SignIconId.ChemSi] = ("Silicon (Si)", "silicon si ore ingot metal storage chemical"),
		[SignIconId.ChemAg] = ("Silver (Ag)", "silver ag ore ingot metal storage chemical"),
		[SignIconId.ChemNi] = ("Nickel (Ni)", "nickel ni ore ingot metal storage chemical"),
		[SignIconId.ChemPb] = ("Lead (Pb)", "lead pb ore ingot metal storage chemical"),
		[SignIconId.ChemCo] = ("Cobalt (Co)", "cobalt co ore ingot metal storage chemical"),
		[SignIconId.ChemU] = ("Uranium (U)", "uranium u nuclear ore ingot metal storage chemical"),
		[SignIconId.ChemC] = ("Coal / Carbon (C)", "coal carbon c charcoal ore fuel storage chemical"),
		[SignIconId.ChemHe] = ("Helium (He)", "helium he gas tank atmos chemical"),
		[SignIconId.ChemO3] = ("Ozone (O3)", "ozone o3 gas tank atmos chemical"),
		[SignIconId.ChemCH4] = ("Methane (CH4)", "methane ch4 gas fuel volatiles tank chemical"),
		[SignIconId.ChemPW] = ("Polluted Water (PW)", "polluted water pw waste liquid tank chemical"),
		[SignIconId.ChemAlc] = ("Alcohol (ALC)", "alcohol alc ethanol liquid tank chemical"),
		[SignIconId.ChemSil] = ("Silanol (Sil)", "silanol sil liquid chemical"),
		[SignIconId.ChemNaCl] = ("Salt Water (NaCl)", "salt water nacl brine liquid chemical"),
		[SignIconId.ChemHCl] = ("Hydrochloric Acid (HCl)", "hydrochloric acid hcl gas liquid chemical"),
		[SignIconId.ChemN2H4] = ("Hydrazine (N2H4)", "hydrazine n2h4 rocket fuel propellant chemical"),
		[SignIconId.ChemAir] = ("Breathable Air (AIR)", "air breathable mix atmos gas tank"),
		[SignIconId.ChemGas] = ("Gas (General)", "gas general tank pipe atmos"),
		[SignIconId.ChemSteel] = ("Steel (STL)", "steel stl alloy ingot metal storage"),
		[SignIconId.ChemInvar] = ("Invar (INV)", "invar inv alloy ingot metal storage"),
		[SignIconId.ChemElectrum] = ("Electrum (ELE)", "electrum ele alloy ingot metal storage"),
		[SignIconId.ChemSolder] = ("Solder (SOL)", "solder sol alloy ingot metal storage"),
		[SignIconId.ChemConstantan] = ("Constantan (CNS)", "constantan cns alloy ingot metal storage"),
		[SignIconId.ChemAstroloy] = ("Astroloy (AST)", "astroloy ast superalloy ingot metal storage"),
		[SignIconId.ChemHastelloy] = ("Hastelloy (HST)", "hastelloy hst superalloy ingot metal storage"),
		[SignIconId.ChemInconel] = ("Inconel (INC)", "inconel inc superalloy ingot metal storage"),
		[SignIconId.ChemStellite] = ("Stellite (SLT)", "stellite slt superalloy ingot metal storage"),
		[SignIconId.ChemWaspaloy] = ("Waspaloy (WSP)", "waspaloy wsp superalloy ingot metal storage"),

		// Faction Emblems & Crests
		[SignIconId.EmblemStarredShield] = ("Starred Shield", "emblem faction crest shield star defence security"),
		[SignIconId.EmblemCrownedShield] = ("Crowned Shield", "emblem faction crest shield crown royal sovereign"),
		[SignIconId.EmblemChessKnight] = ("Chess Knight", "emblem faction crest chess knight horse vanguard"),
		[SignIconId.EmblemOrbitalRings] = ("Orbital Rings", "emblem faction crest orbit planet space ring"),
		[SignIconId.EmblemRocketLaunch] = ("Rocket Launch", "emblem faction crest rocket launch pioneer space"),
		[SignIconId.EmblemPickaxe] = ("Pickaxe", "emblem faction crest pickaxe mining guild ore"),
		[SignIconId.EmblemAnvil] = ("Foundry Anvil", "emblem faction crest anvil forge foundry smith"),
		[SignIconId.EmblemCompassRose] = ("Compass Rose", "emblem faction crest compass rose explorer navigation"),
		[SignIconId.EmblemOwl] = ("Watchful Owl", "emblem faction crest owl bird research wisdom"),
		[SignIconId.EmblemSkullCrossbones] = ("Skull & Crossbones", "emblem faction crest skull crossbones pirate raider"),
		[SignIconId.EmblemCrossedSwords] = ("Crossed Swords", "emblem faction crest crossed swords blade combat"),
		[SignIconId.EmblemHolosphere] = ("Holosphere", "emblem faction crest holosphere globe scanline scifi"),
		[SignIconId.EmblemWolfHead] = ("Wolf Head", "emblem faction crest wolf head pack predator"),
		[SignIconId.EmblemRaven] = ("Raven", "emblem faction crest raven crow bird corvid"),
		[SignIconId.EmblemWingedShield] = ("Winged Shield", "emblem faction crest winged shield wings guard"),
		[SignIconId.EmblemLaurelCrown] = ("Laurel Crown", "emblem faction crest laurel wreath crown republic"),
		[SignIconId.EmblemCrownedSkull] = ("Crowned Skull", "emblem faction crest crowned skull king raider"),
		[SignIconId.EmblemGearHammer] = ("Gear & Hammer", "emblem faction crest gear cog hammer industry guild"),
		[SignIconId.EmblemRingedPlanet] = ("Ringed Planet", "emblem faction crest ringed planet saturn space"),
		[SignIconId.EmblemEagle] = ("Eagle Emblem", "emblem faction crest eagle bird wings heraldry"),
		[SignIconId.EmblemStarFormation] = ("Star Formation", "emblem faction crest star formation stars federation"),
		[SignIconId.EmblemWatchtower] = ("Watchtower", "emblem faction crest watchtower tower outpost fort"),
		[SignIconId.EmblemAnchorCross] = ("Anchor Cross", "emblem faction crest anchor cross moline heraldry")
	};

	/// <summary>
	/// Returns the human-readable label shown in the Sign Picker UI for any icon key.
	/// </summary>
	public static string GetDisplayLabel(string key) {
		if (string.IsNullOrEmpty(key)) return "None";
		Initialize();
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			return builtinEntry.Label;
		}
		if (CustomIcons.TryGetValue(key, out CustomIconEntry entry)) {
			return entry.Label;
		}
		return key;
	}

	/// <summary>
	/// Returns lowercase search keywords used by the Sign Picker search bar for any icon key.
	/// </summary>
	public static string GetSearchText(string key) {
		if (string.IsNullOrEmpty(key)) return "none";
		Initialize();
		if (BuiltinIcons.TryGetValue(key, out BuiltinIconEntry builtinEntry)) {
			return builtinEntry.Keywords;
		}
		if (CustomIcons.TryGetValue(key, out CustomIconEntry entry)) {
			return entry.Keywords;
		}
		return key.ToLowerInvariant();
	}
}
