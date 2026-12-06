"""
Builds the Eastern Front 1941 map data.

Output (Assets/StreamingAssets/Maps/East1941/):
  map.json     vectors in km: coastline, borders (22 June 1941), rivers, lakes, cities, regions, countries
  terrain.png  sim raster, 1 km cells. R = terrain code, G = country id. Row 0 of the PNG is the north edge.

Projection: spherical azimuthal equidistant centred on PROJ_LON/PROJ_LAT (distances from the centre are true,
scale error stays under ~2 % across the map). Keep in sync with WW2.Sim.MapFile.Project / Unproject.

Sources:
  Natural Earth 10m (public domain): land, coastline, modern countries, lakes, rivers.
  Hand-entered (approximate, marked "approx"): the 22 June 1941 borders (German–Soviet demarcation line in Poland,
  Memel, northern Transylvania, Carpatho-Ukraine), terrain regions (marshes, forests, hills), city list.
  Post-war Soviet reservoirs are removed; the river centreline through them is kept.

Usage:
  python tools/build_map.py <natural-earth-geojson-dir>
Get the files from https://github.com/nvkelso/natural-earth-vector/tree/master/geojson
(ne_10m_land, ne_10m_admin_0_countries, ne_10m_coastline, ne_10m_lakes, ne_10m_rivers_lake_centerlines, ne_10m_rivers_europe)
"""
import json, math, os, sys
from shapely.geometry import shape, box, Polygon, LineString, MultiLineString, Point
from shapely.ops import unary_union, linemerge
from shapely import transform as _tf
from PIL import Image, ImageDraw

NE = sys.argv[1] if len(sys.argv) > 1 else "ne"
OUT = os.path.join(os.path.dirname(__file__), "..", "Assets", "StreamingAssets", "Maps", "East1941")

R_EARTH = 6371.0
PROJ_LON, PROJ_LAT = 28.0, 52.5
CELLS_PER_KM = 1

def _fwd(lon, lat):
    l0, p0 = math.radians(PROJ_LON), math.radians(PROJ_LAT)
    l, p = math.radians(lon), math.radians(lat)
    cosc = math.sin(p0) * math.sin(p) + math.cos(p0) * math.cos(p) * math.cos(l - l0)
    c = math.acos(max(-1.0, min(1.0, cosc)))
    k = 1.0 if c < 1e-9 else c / math.sin(c)
    x = R_EARTH * k * math.cos(p) * math.sin(l - l0)
    y = R_EARTH * k * (math.cos(p0) * math.sin(p) - math.sin(p0) * math.cos(p) * math.cos(l - l0))
    return x, y

# Map extent: the box (in projected km) around these anchor points plus a margin
ANCHORS = [(17.0, 54.6), (18.5, 49.0), (21.0, 44.0), (26.1, 44.2), (33.6, 44.3), (39.8, 46.8), (39.8, 56.5), (34.0, 61.0), (24.5, 60.8)]
_ax = [_fwd(*a) for a in ANCHORS]
X0, X1 = min(p[0] for p in _ax) - 20, max(p[0] for p in _ax) + 20
Y0, Y1 = min(p[1] for p in _ax) - 20, max(p[1] for p in _ax) + 20
W_KM, H_KM = round(X1 - X0), round(Y1 - Y0)
GW, GH = W_KM * CELLS_PER_KM, H_KM * CELLS_PER_KM

def km(lon, lat):
    x, y = _fwd(lon, lat)
    return (x - X0, y - Y0)

def proj(geom):
    import numpy as np
    def f(a):
        out = np.empty_like(a)
        for i, (lo, la) in enumerate(a):
            out[i] = km(lo, la)
        return out
    return _tf(geom, f)

# Lon/lat window that covers the projected rectangle (used to clip source data before projecting)
LLBOX = box(14.0, 41.5, 45.5, 62.5)

# ---- Terrain codes (keep in sync with WW2.Sim.Terrain) ----
SEA, PLAIN, FOREST, HILLS, FOREST_HILLS, URBAN, MARSH, LAKE = range(8)

# ---- Countries as of 22 June 1941 (keep ids stable; side is who they fight for on the Eastern Front) ----
COUNTRIES = [  # id, code, name, side
    (1, "GER", "Germany", "Axis"),
    (2, "SOV", "Soviet Union", "Soviet"),
    (3, "ROM", "Romania", "Axis"),
    (4, "HUN", "Hungary", "Axis"),        # at war with the USSR from 27 June
    (5, "SVK", "Slovakia", "Axis"),
    (6, "FIN", "Finland", "Axis"),        # co-belligerent from 25 June
    (7, "SWE", "Sweden", "Neutral"),
    (8, "BUL", "Bulgaria", "Neutral"),    # Axis member, never at war with the USSR
    (9, "OTH", "Other", "Neutral"),
]
# Natural Earth ADM0_A3 -> 1941 country id
NE_TO_1941 = {
    "DEU": 1, "POL": 1, "CZE": 1, "AUT": 1,
    "RUS": 2, "BLR": 2, "UKR": 2, "LTU": 2, "LVA": 2, "EST": 2, "MDA": 2,
    "ROU": 3, "HUN": 4, "SVK": 5, "FIN": 6, "SWE": 7, "BGR": 8,
}

# Hand-entered 1941 changes to modern borders (lon, lat), approximate. Applied in order, each overwrites.
BORDER_FIXES = [
    # Soviet-annexed eastern Poland: everything east of the 1939 demarcation line (Pisa – Narew – Bug – San).
    # The polygon extends well into the USSR; only cells inside modern Poland actually change.
    ("Soviet-annexed Poland", 2, [
        (23.51, 53.95), (23.10, 53.62), (22.70, 53.50), (22.25, 53.43), (21.92, 53.42), (21.88, 53.24),
        (21.70, 53.10), (21.90, 52.85), (22.05, 52.72), (22.55, 52.45), (23.10, 52.30), (23.66, 52.08),
        (23.58, 51.62), (23.65, 51.30), (23.90, 50.85), (24.10, 50.55), (23.90, 50.35), (23.40, 50.22),
        (22.92, 50.08), (22.75, 49.92), (22.78, 49.78), (22.45, 49.60), (22.30, 49.47), (22.55, 49.20),
        (22.88, 49.00), (26.0, 49.0), (26.0, 54.5), (24.0, 54.5)]),
    # East Prussia (modern Kaliningrad oblast) and the Memel territory were German
    ("East Prussia (Kaliningrad)", 1, [(19.3, 54.2), (22.95, 54.2), (22.95, 55.07), (21.27, 55.25), (20.0, 55.35), (19.3, 55.0)]),
    ("Memel territory", 1, [(20.9, 55.26), (21.3, 55.26), (21.88, 55.08), (22.05, 55.40), (21.65, 55.75), (21.40, 55.97), (20.9, 55.98)]),
    # Hungary: Carpatho-Ukraine (1939) and northern Transylvania (1940)
    ("Carpatho-Ukraine", 4, [(22.10, 48.40), (22.60, 49.08), (23.00, 48.95), (23.55, 48.70), (24.25, 48.25), (24.65, 47.95),
                             (23.50, 47.95), (22.90, 47.95), (22.10, 48.40)]),
    ("Northern Transylvania", 4, [(21.50, 46.95), (21.65, 46.75), (22.30, 46.75), (23.00, 46.60), (23.55, 46.62), (24.00, 46.45),
                                  (24.60, 46.30), (25.20, 46.10), (25.60, 45.80), (26.10, 45.75), (26.45, 45.88), (26.15, 46.35),
                                  (25.95, 46.85), (25.65, 47.20), (25.25, 47.55), (24.95, 47.75), (24.6, 47.95), (22.9, 47.95), (21.9, 47.8)]),
    # Southern Dobruja went to Bulgaria in 1940
    ("Southern Dobruja", 8, [(26.95, 44.15), (27.25, 44.12), (27.70, 44.02), (28.0, 43.90), (28.65, 43.75), (28.65, 43.2),
                             (26.95, 43.2)]),
]

def load(name): return json.load(open(os.path.join(NE, name + ".geojson"), encoding="utf-8"))["features"]

def lines_of(g):
    if g.is_empty: return []
    if isinstance(g, LineString): return [g]
    if isinstance(g, MultiLineString): return list(g.geoms)
    if hasattr(g, "geoms"): return [l for x in g.geoms for l in lines_of(x)]
    return []

def polys_of(g):
    if g.is_empty: return []
    if isinstance(g, Polygon): return [g]
    if hasattr(g, "geoms"): return [p for x in g.geoms for p in polys_of(x)]
    return []

def pts(line, tol):
    l = line.simplify(tol)
    return [round(c, 2) for xy in l.coords for c in xy]

RENAME = {"Dnepre": "Dnieper", "Dnipro": "Dnieper", "Dnepr": "Dnieper", "Daugava": "Western Dvina", "Byarezina": "Berezina",
          "Zakhidnyy Buh": "Bug", "Prypyat": "Pripyat", "Donau": "Danube", "Mukhavyets": "Mukhavets", "Haryn": "Horyn",
          "Shelon`": "Shelon", "Pissa": "Pisa", "Seversky Donets": "Donets", "Neman": "Neman", "Yasyelda": "Yaselda",
          "Teteriv": "Teterev", "Dysna": "Disna", "Byesyedz": "Besed"}
MAJOR = {"Dnieper", "Western Dvina", "Neman", "Vistula", "Bug", "Dniester", "Prut", "Danube", "Volga", "Don", "Southern Bug",
         "Desna", "Berezina", "Pripyat", "Neva", "Volkhov", "Narew", "San", "Velikaya", "Sozh", "Donets", "Oka", "Neris",
         "Svir", "Narva", "Luga", "Lovat", "Siret", "Mures", "Tisa", "Olt"}
# Reservoirs built after 1941 (the river centreline through them is kept)
POSTWAR_LAKES = {"Kiev Reservoir", "Kakhovka Reservoir", "Kremenchuk Reservoir", "Kauno marios", "Kostroma Reservoir", "Rybinsk Reservoir"}

# ---- Terrain regions (lon, lat polygons) — approximate, to be refined with real land-cover / elevation data ----
REGIONS = [
    ("Pripyat Marshes", MARSH, [(23.9,52.25),(25.0,52.55),(26.5,52.60),(28.0,52.40),(29.4,52.20),(30.4,51.95),(30.6,51.35),(29.5,51.05),
                                 (28.0,51.15),(26.6,51.20),(25.2,51.35),(24.1,51.60)]),
    ("Biebrza Marshes", MARSH, [(22.30,53.30),(22.65,53.35),(22.95,53.60),(22.80,53.72),(22.45,53.55)]),
    ("Volkhov Swamps", MARSH, [(31.0,58.70),(31.9,58.60),(32.5,59.10),(32.3,59.60),(31.6,59.55),(31.1,59.10)]),
    ("Białowieża Forest", FOREST, [(23.55,52.55),(24.10,52.55),(24.20,52.95),(23.65,52.92)]),
    ("Augustów Forest", FOREST, [(22.95,53.78),(23.65,53.78),(23.70,54.10),(23.05,54.05)]),
    ("Naliboki Forest", FOREST, [(25.90,53.65),(26.80,53.65),(26.90,54.05),(26.00,54.05)]),
    ("Berezina Forests", FOREST, [(28.2,53.3),(29.4,53.4),(29.8,54.3),(28.6,54.6),(27.9,54.0)]),
    ("Bryansk Forest", FOREST, [(33.3,52.8),(34.8,52.8),(35.0,53.7),(33.6,53.8)]),
    ("Valdai Hills", FOREST_HILLS, [(32.0,56.8),(33.6,56.9),(34.0,57.8),(32.6,58.1),(31.8,57.4)]),
    ("Novgorod–Leningrad Forests", FOREST, [(29.0,58.2),(30.6,58.4),(31.0,59.0),(30.8,59.5),(29.6,59.5),(28.6,59.0)]),
    ("Tikhvin Forests", FOREST, [(32.6,59.2),(34.8,59.2),(35.0,60.3),(33.0,60.3)]),
    ("Karelian Isthmus Forests", FOREST, [(28.6,60.3),(30.0,60.1),(30.6,60.6),(29.6,61.0),(28.6,60.8)]),
    ("Eastern Carpathians", FOREST_HILLS, [(21.5,49.45),(22.5,49.40),(23.5,49.00),(24.5,48.40),(25.3,47.80),(25.9,47.00),(26.3,46.20),
                                           (26.4,45.60),(25.8,45.55),(25.4,46.20),(25.1,47.00),(24.5,47.60),(23.6,48.20),(22.6,48.80),(21.6,49.10)]),
    ("Southern Carpathians", FOREST_HILLS, [(22.3,45.60),(23.5,45.65),(24.6,45.60),(25.8,45.55),(25.6,45.25),(24.5,45.30),(23.3,45.25),(22.2,45.25)]),
    ("Apuseni Mountains", FOREST_HILLS, [(22.4,46.30),(23.3,46.30),(23.3,46.95),(22.4,46.95)]),
    ("Transylvanian Plateau", HILLS, [(23.4,46.00),(25.2,46.00),(25.0,47.20),(23.6,47.20)]),
    ("Crimean Mountains", FOREST_HILLS, [(33.6,44.45),(34.4,44.60),(35.2,44.85),(35.1,45.00),(34.4,44.85),(33.7,44.70)]),
    ("Volhynian Upland", HILLS, [(24.2,50.35),(25.6,50.25),(26.4,50.15),(26.2,49.85),(25.0,49.95),(24.2,50.05)]),
]

# ---- Cities: name (1941 English usage), lon, lat, tier (1 capital/metropolis, 2 city, 3 town of operational note) ----
CITIES = [
    ("Moscow",37.62,55.75,1),("Leningrad",30.32,59.94,1),("Kiev",30.52,50.45,1),("Warsaw",21.01,52.23,1),("Minsk",27.56,53.90,1),
    ("Riga",24.11,56.95,1),("Bucharest",26.10,44.43,1),("Helsinki",24.94,60.17,1),("Kharkov",36.23,49.99,1),("Odessa",30.73,46.48,1),
    ("Königsberg",20.51,54.71,1),("Tallinn",24.75,59.44,1),
    ("Kaunas",23.90,54.90,2),("Vilnius",25.28,54.69,2),("Danzig",18.65,54.35,2),("Lublin",22.57,51.25,2),("Kraków",19.94,50.06,2),
    ("Lvov",24.03,49.84,2),("Białystok",23.16,53.13,2),("Grodno",23.83,53.68,2),("Brest-Litovsk",23.69,52.10,2),("Smolensk",32.05,54.78,2),
    ("Vitebsk",30.20,55.19,2),("Mogilev",30.33,53.90,2),("Gomel",30.98,52.44,2),("Bobruisk",29.22,53.14,2),("Orsha",30.41,54.51,2),
    ("Polotsk",28.80,55.49,2),("Pskov",28.33,57.82,2),("Novgorod",31.27,58.52,2),("Daugavpils",26.53,55.87,2),("Šiauliai",23.32,55.93,2),
    ("Libau",21.01,56.51,2),("Tartu",26.72,58.38,2),("Narva",28.19,59.38,2),("Vyborg",28.75,60.71,2),("Kalinin",35.90,56.86,2),
    ("Tula",37.62,54.19,2),("Bryansk",34.37,53.25,2),("Orel",36.08,52.97,2),("Kursk",36.19,51.73,2),("Zhitomir",28.66,50.25,2),
    ("Vinnitsa",28.47,49.23,2),("Rovno",26.25,50.62,2),("Lutsk",25.33,50.75,2),("Tarnopol",25.59,49.55,2),("Chernovtsy",25.94,48.29,2),
    ("Kishinev",28.86,47.01,2),("Iași",27.59,47.16,2),("Galați",28.05,45.44,2),("Constanța",28.65,44.18,2),("Ploiești",26.02,44.94,2),
    ("Cluj",23.60,46.77,2),("Debrecen",21.63,47.53,2),("Košice",21.26,48.72,2),("Dnepropetrovsk",35.05,48.46,2),("Zaporozhye",35.14,47.84,2),
    ("Nikolaev",31.99,46.97,2),("Kherson",32.62,46.64,2),("Sevastopol",33.52,44.62,2),("Simferopol",34.10,44.95,2),("Rostov",39.72,47.23,2),
    ("Stalino",37.80,48.00,2),("Poltava",34.55,49.59,2),("Kremenchug",33.42,49.07,2),("Krivoi Rog",33.39,47.91,2),("Kirovograd",32.26,48.51,2),
    ("Uman",30.22,48.75,2),("Chernigov",31.29,51.49,2),("Vyazma",34.30,55.21,2),("Rzhev",34.33,56.26,2),("Velikiye Luki",30.53,56.34,2),
    ("Kaluga",36.26,54.51,2),("Tilsit",21.88,55.08,2),("Memel",21.13,55.71,2),
    ("Suwałki",22.93,54.10,3),("Augustów",22.98,53.84,3),("Alytus",24.05,54.40,3),("Raseiniai",23.12,55.37,3),("Kėdainiai",23.97,55.29,3),
    ("Tauragė",22.29,55.25,3),("Łomża",22.07,53.18,3),("Ostrołęka",21.57,53.08,3),("Volkovysk",24.47,53.16,3),("Slonim",25.32,53.09,3),
    ("Baranovichi",26.01,53.13,3),("Novogrudok",25.82,53.60,3),("Kobrin",24.36,52.21,3),("Pinsk",26.10,52.12,3),("Mozyr",29.25,52.05,3),
    ("Rogachev",30.05,53.09,3),("Zhlobin",30.03,52.89,3),("Lepel",28.70,54.88,3),("Borisov",28.51,54.23,3),("Nevel",29.92,56.02,3),
    ("Yelnya",33.18,54.57,3),("Roslavl",32.86,53.95,3),("Dubno",25.74,50.42,3),("Brody",25.15,50.08,3),("Sokal",24.28,50.48,3),
    ("Przemyśl",22.77,49.78,3),("Jarosław",22.68,50.02,3),("Hrubieszów",23.89,50.81,3),("Terespol",23.62,52.08,3),("Siedlce",22.29,52.17,3),
    ("Berdichev",28.58,49.90,3),("Proskurov",26.99,49.42,3),("Kamenets-Podolsky",26.58,48.68,3),("Mogilev-Podolsky",27.79,48.45,3),
    ("Bălți",27.93,47.76,3),("Tiraspol",29.63,46.84,3),("Perekop",33.79,46.16,3),("Kerch",36.47,45.35,3),("Melitopol",35.37,46.85,3),
    ("Taganrog",38.90,47.21,3),("Staraya Russa",31.36,57.99,3),("Kholm",31.13,57.15,3),("Luga",29.85,58.74,3),("Kingisepp",28.60,59.37,3),
    ("Tikhvin",33.60,59.64,3),("Volkhov",32.34,59.93,3),("Schlüsselburg",31.04,59.95,3),("Ostrov",28.35,57.34,3),("Jēkabpils",25.86,56.50,3),
    ("Jelgava",23.72,56.65,3),("Pärnu",24.50,58.38,3),("Toropets",31.63,56.50,3),("Demidov",31.51,55.27,3),("Kalinkovichi",29.33,52.13,3),
    ("Korosten",28.65,50.95,3),("Novograd-Volynsky",27.62,50.59,3),("Belaya Tserkov",30.11,49.80,3),("Cherkassy",32.06,49.44,3),
    ("Konotop",33.20,51.24,3),("Lokhvitsa",33.27,50.36,3),
]
URBAN_R = {1: 4.0, 2: 2.0, 3: 0.8}
URBAN_R_OVERRIDE = {"Moscow": 9.0, "Leningrad": 8.0, "Kiev": 6.0, "Warsaw": 5.0}

def main():
    os.makedirs(OUT, exist_ok=True)
    out = {"name": "Eastern Front 1941", "projLon": PROJ_LON, "projLat": PROJ_LAT, "originX": X0, "originY": Y0,
           "earthRadiusKm": R_EARTH, "widthKm": W_KM, "heightKm": H_KM,
           "cellsPerKm": CELLS_PER_KM, "gridW": GW, "gridH": GH,
           "countries": [{"id": i, "code": c, "name": n, "side": s} for i, c, n, s in COUNTRIES],
           "coast": [], "borders": [], "rivers": [], "lakes": [], "cities": [], "regions": []}
    VIEW = box(0, 0, W_KM, H_KM)

    img = Image.new("RGB", (GW, GH), (SEA, 0, 0))
    d = ImageDraw.Draw(img)
    def px(x, y): return (x * CELLS_PER_KM, (H_KM - y) * CELLS_PER_KM)
    def poly_px(p): return [px(*c) for c in p.exterior.coords]

    # Land base (country 9 = other)
    for ft in load("ne_10m_land"):
        g = shape(ft["geometry"])
        if not g.intersects(LLBOX): continue
        for p in polys_of(proj(g.intersection(LLBOX)).intersection(VIEW)):
            d.polygon(poly_px(p), fill=(PLAIN, 9, 0))
            for hole in p.interiors: d.polygon([px(*c) for c in hole.coords], fill=(SEA, 0, 0))

    # Modern countries mapped to 1941 owners
    for ft in load("ne_10m_admin_0_countries"):
        cid = NE_TO_1941.get(ft["properties"].get("ADM0_A3"))
        if not cid: continue
        g = shape(ft["geometry"])
        if not g.intersects(LLBOX): continue
        for p in polys_of(proj(g.intersection(LLBOX)).intersection(VIEW)):
            d.polygon(poly_px(p), fill=(PLAIN, cid, 0))

    arr = img.load()
    def paint_country(poly_km, cid):
        mask = Image.new("L", (GW, GH), 0)
        ImageDraw.Draw(mask).polygon([px(*c) for c in poly_km.exterior.coords], fill=1)
        bb = mask.getbbox()
        if not bb: return
        m = mask.load()
        for yy in range(bb[1], bb[3]):
            for xx in range(bb[0], bb[2]):
                if m[xx, yy] and arr[xx, yy][0] != SEA and arr[xx, yy][1] != 9:
                    arr[xx, yy] = (arr[xx, yy][0], cid, 0)

    for name, cid, ll in BORDER_FIXES:
        paint_country(Polygon([km(*c) for c in ll]), cid)

    # Terrain regions (keep country id)
    for name, code, ll in REGIONS:
        poly = Polygon([km(*c) for c in ll])
        out["regions"].append({"name": name, "terrain": code, "approx": True, "pts": [round(v, 1) for xy in poly.exterior.coords for v in xy]})
        mask = Image.new("L", (GW, GH), 0)
        ImageDraw.Draw(mask).polygon([px(*c) for c in poly.exterior.coords], fill=1)
        bb = mask.getbbox()
        if not bb: continue
        m = mask.load()
        for yy in range(bb[1], bb[3]):
            for xx in range(bb[0], bb[2]):
                if m[xx, yy] and arr[xx, yy][0] != SEA:
                    arr[xx, yy] = (code, arr[xx, yy][1], 0)

    # Lakes (pre-war only)
    lake_names = []
    for ft in load("ne_10m_lakes"):
        nm = ft["properties"].get("name") or ""
        if nm in POSTWAR_LAKES: continue
        g = shape(ft["geometry"])
        if not g.intersects(LLBOX): continue
        for p in polys_of(proj(g.intersection(LLBOX)).intersection(VIEW)):
            if p.area < 4: continue
            out["lakes"].append({"name": nm, "pts": pts(p.exterior, 0.3)})
            d.polygon(poly_px(p), fill=(LAKE, 0, 0))
            lake_names.append(nm)

    # Urban
    for name, lon, lat, tier in CITIES:
        x, y = km(lon, lat)
        if not (0 <= x < W_KM and 0 <= y < H_KM): continue
        r = URBAN_R_OVERRIDE.get(name, URBAN_R[tier])
        cx, cy = px(x, y); rr = max(r * CELLS_PER_KM, 0.6)
        gx, gy = min(max(int(cx), 0), GW - 1), min(max(int(cy), 0), GH - 1)
        cid = arr[gx, gy][1]
        if tier < 3 or r >= 1.0:
            d.ellipse([cx - rr, cy - rr, cx + rr, cy + rr], fill=(URBAN, cid, 0))
        elif arr[gx, gy][0] != SEA:
            arr[gx, gy] = (URBAN, cid, 0)
        out["cities"].append({"name": name, "x": round(x, 2), "y": round(y, 2), "tier": tier, "country": cid})

    # Coastline
    for ft in load("ne_10m_coastline"):
        g = shape(ft["geometry"])
        if not g.intersects(LLBOX): continue
        for l in lines_of(proj(g.intersection(LLBOX)).intersection(VIEW)):
            if l.length < 1: continue
            out["coast"].append({"pts": pts(l, 0.3)})

    # 1941 borders: traced from the raster (edges between different country ids on land), merged into polylines
    out["borders"] = trace_borders(arr)

    # Rivers (rivers + centrelines through lakes/reservoirs)
    for fname in ("ne_10m_rivers_lake_centerlines", "ne_10m_rivers_europe"):
        for ft in load(fname):
            p = ft["properties"]
            if p.get("featurecla") not in ("River", "Lake Centerline"): continue
            g = shape(ft["geometry"])
            if not g.intersects(LLBOX): continue
            name = RENAME.get(p.get("name"), p.get("name") or "")
            for l in lines_of(proj(g.intersection(LLBOX)).intersection(VIEW)):
                if l.length < 3: continue
                out["rivers"].append({"name": name, "major": name in MAJOR, "approx": False, "canal": False, "pts": pts(l, 0.3)})

    img.save(os.path.join(OUT, "terrain.png"), optimize=True)
    with open(os.path.join(OUT, "map.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, separators=(",", ":"))
    print(f"grid {GW}x{GH} ({W_KM}x{H_KM} km)  origin ({X0:.1f},{Y0:.1f})  rivers {len(out['rivers'])}  coast {len(out['coast'])}  "
          f"borders {len(out['borders'])}  lakes {len(out['lakes'])}  cities {len(out['cities'])}")

def trace_borders(arr):
    """Cell-edge segments between different land countries, merged and simplified into polylines (km)."""
    segs = []
    c = CELLS_PER_KM
    for y in range(GH):
        for x in range(GW):
            t, cid, _ = arr[x, y]
            if t in (SEA, LAKE): continue
            if x + 1 < GW:
                t2, c2, _ = arr[x + 1, y]
                if t2 not in (SEA, LAKE) and c2 != cid:
                    X = (x + 1) / c; segs.append(((X, H_KM - y / c), (X, H_KM - (y + 1) / c)))
            if y + 1 < GH:
                t2, c2, _ = arr[x, y + 1]
                if t2 not in (SEA, LAKE) and c2 != cid:
                    Y = H_KM - (y + 1) / c; segs.append(((x / c, Y), ((x + 1) / c, Y)))
    merged = linemerge(MultiLineString(segs))
    res = []
    for l in lines_of(merged):
        if l.length < 3: continue
        res.append({"pts": pts(l.simplify(0.8), 0.8)})
    return res

if __name__ == "__main__":
    main()
