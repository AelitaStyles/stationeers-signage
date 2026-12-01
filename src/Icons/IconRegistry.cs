// Copyright (c) 2026 Aelita Styles
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Reflection;
using Signage.Prefabs;
using Signage.Utilities;
using UnityEngine;

namespace Signage.Icons;

/// <summary>
/// Built-in monochrome sign icons backed by embedded PNGs (plus the procedural Line Circle badge).
/// </summary>
public enum SignIconId {
	None = 0,
	Airlock = 8,
	Battery = 12,
	Storage = 13,
	Food = 14,
	Workshop = 15,
	Info = 21,
	Recycle = 22,
	EvaSuit = 26,
	Circle = 28,

	// ISO 7010 Emergency & Safe Condition (E*)
	IsoE001 = 100,
	IsoE003 = 101,
	IsoE007 = 102,
	IsoE015 = 103,
	IsoE020 = 104,
	IsoE021 = 105,
	IsoE029 = 106,
	IsoE031 = 107,
	IsoE049 = 108,
	IsoE059 = 109,
	IsoE074 = 110,

	// ISO 7010 Fire Safety (F*)
	IsoF001 = 120,
	IsoF005 = 121,
	IsoF014 = 122,

	// ISO 7010 Mandatory Action (M*)
	IsoM001 = 130,
	IsoM011 = 131,
	IsoM014 = 132,
	IsoM015 = 133,
	IsoM017 = 134,
	IsoM024 = 135,
	IsoM028 = 136,
	IsoM030 = 137,
	IsoM037 = 138,
	IsoM047 = 139,

	// ISO 7010 Prohibition (P*)
	IsoP001 = 150,
	IsoP003 = 151,
	IsoP004 = 152,
	IsoP005 = 153,
	IsoP020 = 154,
	IsoP022 = 155,
	IsoP023 = 156,
	IsoP024 = 157,
	IsoP031 = 158,
	IsoP048 = 159,
	IsoP071 = 160,
	IsoP072 = 161,
	IsoP080 = 162,

	// ISO 7010 Warning (W*)
	IsoW001 = 170,
	IsoW002 = 171,
	IsoW003 = 172,
	IsoW007 = 173,
	IsoW008 = 174,
	IsoW009 = 175,
	IsoW010 = 176,
	IsoW012 = 177,
	IsoW016 = 178,
	IsoW018 = 179,
	IsoW020 = 180,
	IsoW021 = 181,
	IsoW026 = 182,
	IsoW029 = 183,
	IsoW041 = 184,
	IsoW070 = 185,
	IsoW071 = 186,
	IsoW079 = 187,
	IsoW080 = 188,

	// Bare monochrome ISO inner symbols (no triangle / ring)
	BareToxic = 201,
	BareTrash = 207,

	// ISO 7001 Public Information Symbols
	IsoBp003 = 300,
	IsoBp008 = 301,
	IsoCf002 = 302,
	IsoCf003 = 303,
	IsoCf005 = 304,
	IsoCf006 = 305,
	IsoCf007 = 306,
	IsoCf008 = 307,
	IsoCf010 = 308,
	IsoCf020 = 309,
	IsoPf002 = 310,
	IsoPf003 = 311,
	IsoPf008 = 312,
	IsoPf010 = 313,
	IsoPf014 = 314,
	IsoPf019 = 315,
	IsoPf021 = 316,
	IsoPf025 = 317,
	IsoPf037 = 318,
	IsoPf054 = 319,
	IsoPf077 = 320,
	IsoPf078 = 321,
	IsoSa004 = 322,
	IsoTc001 = 323,
	IsoTc018 = 324,
	IsoTf019 = 325,
	IsoTf037 = 326,
	IsoTf044 = 327,
	IsoPf020 = 328,
	IsoPf032 = 329,

	// Stationeers Base Systems & Vehicles
	Solar = 400,
	Wind = 401,
	Generator = 402,
	Foundry = 403,
	Ingots = 404,
	Mine = 405,
	Factory = 406,
	LaunchTower = 407,
	Atmospherics = 408,
	PipeValve = 409,
	WaterTreatment = 410,
	BlastDoor = 411,
	Lockers = 412,
	VehicleBay = 413,
	LogicChip = 414,
	MonorailPassenger = 415,
	MonorailCargo = 416,
	Shuttle = 417,
	Rover = 418,
	CargoRover = 419,
	Bike = 420,

	// Stationeers Gases & Elements (Storage / Pipe Labels)
	ChemO2 = 450,
	ChemN2 = 451,
	ChemCO2 = 452,
	ChemH2 = 453,
	ChemN2O = 454,
	ChemH2O = 455,
	ChemX = 456,
	ChemFe = 457,
	ChemCu = 458,
	ChemAu = 459,
	ChemSi = 460,
	ChemAg = 461,
	ChemNi = 462,
	ChemPb = 463,
	ChemCo = 464,
	ChemU = 465,
	ChemC = 466,
	ChemHe = 467,
	ChemO3 = 468,
	ChemCH4 = 469,
	ChemPW = 470,
	ChemAlc = 471,
	ChemSil = 472,
	ChemNaCl = 473,
	ChemHCl = 474,
	ChemN2H4 = 475,
	ChemAir = 476,
	ChemGas = 477,

	// Stationeers Alloys & Superalloys (3-letter uppercase codes to never collide with real elements)
	ChemSteel = 480,
	ChemInvar = 481,
	ChemElectrum = 482,
	ChemSolder = 483,
	ChemConstantan = 484,
	ChemAstroloy = 485,
	ChemHastelloy = 486,
	ChemInconel = 487,
	ChemStellite = 488,
	ChemWaspaloy = 489
}

/// <summary>
/// ISO 3864 directional arrows used on wide signs, flag signs, and strip labels.
/// </summary>
public enum ArrowDirection {
	None = 0,
	Left = 1,
	Right = 2,
	Up = 3,
	Down = 4,
	UpLeft = 5,
	UpRight = 6,
	DownLeft = 7,
	DownRight = 8
}

/// <summary>
/// Lazy-loading registry for embedded monochrome sign icons, picker thumbnails, and arrows.
/// </summary>
public static class IconRegistry {
	public static readonly SignIconId[] AllIcons = (SignIconId[])Enum.GetValues(typeof(SignIconId));
	public static readonly ArrowDirection[] AllArrows = (ArrowDirection[])Enum.GetValues(typeof(ArrowDirection));

	private static readonly Dictionary<SignIconId, string> IconResourceNames = new();
	private static readonly Dictionary<ArrowDirection, string> ArrowResourceNames = new();
	private static readonly Dictionary<SignIconId, Texture2D> IconTextures = new();
	private static readonly Dictionary<SignIconId, Texture2D> PickerThumbnails = new();
	private static readonly Dictionary<ArrowDirection, Texture2D> ArrowTextures = new();
	private static Assembly _assembly;
	private static string[] _allResources;
	private static bool _initialized;

	/// <summary>
	/// Indexes embedded resource names only — actual PNG decoding is deferred lazily per icon on first use.
	/// </summary>
	public static void Initialize() {
		if (_initialized) {
			return;
		}
		_initialized = true;

		_assembly = typeof(IconRegistry).Assembly;
		_allResources = _assembly.GetManifestResourceNames();

		foreach (SignIconId id in AllIcons) {
			if (id == SignIconId.None || id == SignIconId.Circle) {
				continue;
			}
			string match = FindResource(_allResources, $"Icon_{id}.png");
			if (match != null) {
				IconResourceNames[id] = match;
			}
		}

		foreach (ArrowDirection dir in AllArrows) {
			if (dir == ArrowDirection.None) {
				continue;
			}
			string match = FindResource(_allResources, $"Arrow_{dir}.png");
			if (match != null) {
				ArrowResourceNames[dir] = match;
			}
		}
	}

	/// <summary>
	/// Destroys all lazily decoded icon, thumbnail, and arrow textures on plugin teardown.
	/// </summary>
	internal static void Shutdown() {
		foreach (Texture2D tex in IconTextures.Values) {
			if (tex != null) UnityEngine.Object.Destroy(tex);
		}
		IconTextures.Clear();

		foreach (Texture2D tex in PickerThumbnails.Values) {
			if (tex != null) UnityEngine.Object.Destroy(tex);
		}
		PickerThumbnails.Clear();

		foreach (Texture2D tex in ArrowTextures.Values) {
			if (tex != null) UnityEngine.Object.Destroy(tex);
		}
		ArrowTextures.Clear();
	}

	/// <summary>
	/// Lazily decodes and caches the full-resolution readable icon texture for sign compositing.
	/// </summary>
	public static Texture2D GetIconTexture(SignIconId id) {
		if (id == SignIconId.None) return null;
		Initialize();
		if (IconTextures.TryGetValue(id, out Texture2D cached)) {
			return cached;
		}

		Texture2D tex = id == SignIconId.Circle
			? CreateCircleIconTexture(128)
			: (IconResourceNames.TryGetValue(id, out string res) ? LoadEmbeddedResource(_assembly, res, makeNoLongerReadable: false) : null);

		IconTextures[id] = tex;
		return tex;
	}

	/// <summary>
	/// Lazily creates a 64x64 non-readable GPU thumbnail for the Sign Picker grid
	/// so full-resolution icon textures are only decoded when placed on a sign.
	/// </summary>
	public static Texture2D GetPickerThumbnail(SignIconId id) {
		if (id == SignIconId.None) return null;
		Initialize();
		if (PickerThumbnails.TryGetValue(id, out Texture2D cached)) {
			return cached;
		}

		Texture2D thumb;
		if (id == SignIconId.Circle) {
			thumb = CreateCircleIconTexture(64, makeNoLongerReadable: true);
		} else if (IconTextures.TryGetValue(id, out Texture2D full) && full != null) {
			thumb = DownsampleToGpuOnly(full, 64);
		} else if (IconResourceNames.TryGetValue(id, out string res)) {
			Texture2D temp = LoadEmbeddedResource(_assembly, res, makeNoLongerReadable: false);
			if (temp != null) {
				thumb = DownsampleToGpuOnly(temp, 64);
				UnityEngine.Object.Destroy(temp);
			} else {
				thumb = null;
			}
		} else {
			thumb = null;
		}

		PickerThumbnails[id] = thumb;
		return thumb;
	}

	/// <summary>
	/// Lazily decodes and caches the requested arrow texture.
	/// </summary>
	public static Texture2D GetArrowTexture(ArrowDirection dir) {
		if (dir == ArrowDirection.None) return null;
		Initialize();
		if (ArrowTextures.TryGetValue(dir, out Texture2D cached)) {
			return cached;
		}

		Texture2D tex = ArrowResourceNames.TryGetValue(dir, out string res)
			? LoadEmbeddedResource(_assembly, res, makeNoLongerReadable: false)
			: null;
		ArrowTextures[dir] = tex;
		return tex;
	}

	/// <summary>
	/// Mirrors a directional arrow horizontally for the reverse side of a projecting flag sign.
	/// </summary>
	public static ArrowDirection MirrorHorizontal(ArrowDirection dir) => dir switch {
		ArrowDirection.Left => ArrowDirection.Right,
		ArrowDirection.Right => ArrowDirection.Left,
		ArrowDirection.UpLeft => ArrowDirection.UpRight,
		ArrowDirection.UpRight => ArrowDirection.UpLeft,
		ArrowDirection.DownLeft => ArrowDirection.DownRight,
		ArrowDirection.DownRight => ArrowDirection.DownLeft,
		_ => dir
	};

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
		[SignIconId.ChemWaspaloy] = ("Waspaloy (WSP)", "waspaloy wsp superalloy ingot metal storage")
	};

	/// <summary>
	/// Returns the human-readable label shown in the Sign Picker UI.
	/// </summary>
	public static string GetDisplayLabel(SignIconId id) =>
		IconCatalog.TryGetValue(id, out var entry) ? entry.Label : id.ToString();

	/// <summary>
	/// Returns lowercase search keywords used by the Sign Picker search bar.
	/// </summary>
	public static string GetSearchText(SignIconId id) =>
		IconCatalog.TryGetValue(id, out var entry) ? entry.Keywords : GetDisplayLabel(id).ToLowerInvariant();

	private static Texture2D CreateCircleIconTexture(int size, bool makeNoLongerReadable = false) {
		Color32[] pixels = new Color32[size * size];
		float center = size * 0.5f;
		float radius = size * 0.42f;
		for (int y = 0; y < size; y++) {
			float dy = (y + 0.5f) - center;
			int row = y * size;
			for (int x = 0; x < size; x++) {
				float dx = (x + 0.5f) - center;
				float dist = Mathf.Sqrt(dx * dx + dy * dy);
				float cov = Mathf.Clamp01(radius + 0.75f - dist);
				byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(cov * 255f), 0, 255);
				pixels[row + x] = new Color32(255, 255, 255, a);
			}
		}
		Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false) {
			name = "SignageIcon_Circle",
			wrapMode = TextureWrapMode.Clamp,
			filterMode = FilterMode.Bilinear
		};
		tex.SetPixels32(pixels);
		tex.Apply(updateMipmaps: false, makeNoLongerReadable: makeNoLongerReadable);
		return tex;
	}

	private static Texture2D DownsampleToGpuOnly(Texture2D src, int targetSize) {
		Texture2D thumb = TextureUtility.BlitToReadable(
			src,
			targetSize,
			targetSize,
			mipChain: false,
			makeNoLongerReadable: true,
			readWrite: RenderTextureReadWrite.Default
		);
		if (thumb != null) {
			thumb.wrapMode = TextureWrapMode.Clamp;
			thumb.filterMode = FilterMode.Bilinear;
		}
		return thumb;
	}

	private static string FindResource(string[] resources, string suffix) {
		if (resources == null) return null;
		foreach (string res in resources) {
			if (res.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) {
				return res;
			}
		}
		return null;
	}

	private static Texture2D LoadEmbeddedResource(Assembly asm, string resourceName, bool makeNoLongerReadable) {
		byte[] data = PrefabUtility.ReadEmbeddedResource(asm, resourceName);
		if (data == null) {
			return null;
		}

		Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
		if (!ImageConversion.LoadImage(tex, data, markNonReadable: makeNoLongerReadable)) {
			UnityEngine.Object.Destroy(tex);
			return null;
		}
		tex.wrapMode = TextureWrapMode.Clamp;
		tex.filterMode = FilterMode.Bilinear;
		return tex;
	}
}
