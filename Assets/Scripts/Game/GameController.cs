using System.IO;
using WW2.Sim;
using UnityEngine;

namespace WW2.Game
{
    /// <summary>
    /// Boots the game when you press Play (the scene only needs to exist): loads the scenario and its map, builds the
    /// simulation, the map view, the frontline, the counters and the HUD, and handles global hotkeys.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class GameController : MonoBehaviour
    {
        public const string ScenarioName = "Barbarossa1941";
        /// <summary>Opening view: the whole front from the Baltic to the Black Sea.</summary>
        static readonly Vector2 HomeLonLat = new Vector2(26.5f, 51.6f);
        const float HomeHalfHeightKm = 560f;

        public static GameController Instance { get; private set; }

        public GameClock Clock { get; private set; }
        public World World { get; private set; }
        public MapView Map { get; private set; }
        public FrontView Front { get; private set; }
        public MapCamera Cam { get; private set; }
        public UnitLayer Units { get; private set; }
        public Hud Hud { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Instance != null) return;
            new GameObject("WW2").AddComponent<GameController>();
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            Application.targetFrameRate = 60;
            Application.runInBackground = true;

            var camera = Camera.main;
            if (camera == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                camera = go.AddComponent<Camera>();
            }
            Cam = camera.GetComponent<MapCamera>();
            if (Cam == null) Cam = camera.gameObject.AddComponent<MapCamera>();

            string scenarioPath = Path.Combine(Application.streamingAssetsPath, "Scenarios", ScenarioName, "scenario.json");
            var scenario = JsonUtility.FromJson<ScenarioFile>(File.ReadAllText(scenarioPath));

            Map = new GameObject("Map").AddComponent<MapView>();
            Map.Load(string.IsNullOrEmpty(scenario.map) ? "East1941" : scenario.map, Cam);

            World = new World(Map.Data, Map.Grid);
            foreach (var p in World.Load(scenario)) Debug.LogWarning("Scenario: " + p);
            Debug.Log(string.Format("Loaded {0}: {1} formations, {2} on the map", scenario.name, World.Formations.Count, World.Units.Count));

            Clock = new GameClock(World.Start);
            Clock.Ticked += _ => World.Tick(Clock.Darkness, Clock.Now);

            Front = new GameObject("Front").AddComponent<FrontView>();
            Front.Bind(World, Cam);

            gameObject.AddComponent<MapLabels>().Bind(this);
            Units = gameObject.AddComponent<UnitLayer>();
            Units.Bind(this);
            Hud = gameObject.AddComponent<Hud>();
            Hud.Bind(this);

            Home();
        }

        void Home()
        {
            float x, y;
            Map.Data.Project(HomeLonLat.x, HomeLonLat.y, out x, out y);
            Cam.LookAt(new Vector2(x, y), HomeHalfHeightKm);
        }

        public void SetMapMode(MapMode mode)
        {
            Map.SetMode(mode);
            Front.ShowOverlay = mode == MapMode.Terrain;
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Space)) Clock.TogglePause();
            for (int s = 1; s <= GameClock.MaxSpeed; s++)
                if (Input.GetKeyDown(KeyCode.Alpha0 + s) || Input.GetKeyDown(KeyCode.Keypad0 + s)) Clock.SetSpeed(s);
            if (Input.GetKeyDown(KeyCode.T)) SetMapMode(MapMode.Terrain);
            if (Input.GetKeyDown(KeyCode.P)) SetMapMode(MapMode.Political);
            if (Input.GetKeyDown(KeyCode.G)) Cam.ShowGrid = !Cam.ShowGrid;
            if (Input.GetKeyDown(KeyCode.H) || Input.GetKeyDown(KeyCode.Home)) Home();
            if (Input.GetKeyDown(KeyCode.F1)) Hud.ShowHelp = !Hud.ShowHelp;

            Clock.Advance(Time.unscaledDeltaTime);
        }
    }
}
