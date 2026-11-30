using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// One indoor level, based on the original Ember Tonic recipe.
public class AlchemistLevel : MonoBehaviour
{
    // Tracks whether the player is still brewing or has successfully finished the level.
    enum Phase { Brewing, Complete }
    // Identifies the interaction type so one interaction method can handle every station and ingredient.
    enum Kind { Ingredient, Water, Cut, Heat, Pot, Serve }
    // Stores an interactable object, its type, ingredient ID, display name and reachable grid cell.
    class Target { public Kind kind; public int ingredient; public string label; public GameObject obj; public Vector2Int approach; }
    // Ingredient IDs are array indices; the color array uses the same ordering.
    readonly string[] names = { "Ember Root", "Nightbell Leaves", "Sun Honey", "Moonstone", "Frost Lily", "Dragon Scale" };
    // Maps raycast collider hits to gameplay targets without searching the entire scene.
    readonly Dictionary<Collider, Target> targets = new Dictionary<Collider, Target>();
    // Keeps references to ingredients so failed attempts can restore them.
    readonly Target[] ingredients = new Target[6];
    // Stores station references by station type.
    readonly Dictionary<Kind, Target> stations = new Dictionary<Kind, Target>();
    // Records ingredient IDs in the exact order they were added to the cauldron.
    readonly List<int> added = new List<int>();
    // Parallel list recording the preparation flags for each added ingredient.
    readonly List<int> preparations = new List<int>();
    // The navigation grid contains 12 by 12 cells, each two world units wide.
    const int N = 12;
    // True marks cells occupied by walls or furniture.
    bool[,] blocked = new bool[N, N];
    // Initial state: brewing is allowed until a correct potion is served.
    Phase phase = Phase.Brewing;
    // Tracks stirring count, held ingredient (-1 means empty hands), random seed and preparation flags.
    int mixes, held = -1, seed, preparation;
    // Tracks base liquid, journal visibility and whether the brewing order was violated.
    bool poured, book, invalidOrder;
    // Vertical camera angle, separate from horizontal player rotation.
    float pitch;
    // The player transform controls yaw; its child eye transform controls pitch.
    Transform player, eye;
    CharacterController controller;
    Camera cam;
    string feedback = "A damaged recipe page lies in your journal. B: open journal.";
    // Converts a grid coordinate to the center of a cell on the X/Z plane.
    Vector3 Pos(Vector2Int c) => new Vector3(c.x * 2 + 1, 0, c.y * 2 + 1);
    // Converts a world position back to a grid coordinate and clamps it inside the grid.
    Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.Clamp((int)(p.x / 2), 0, N - 1), Mathf.Clamp((int)(p.z / 2), 0, N - 1));
    // Registers a collider as an interaction target and stores its metadata for later use.
    void Register(GameObject o, Kind kind, string label, Vector2Int approach, int id = -1)
    {
        var t = new Target { obj = o, kind = kind, label = label, approach = approach, ingredient = id }; targets.Add(o.GetComponent<Collider>(), t);
        if (kind == Kind.Ingredient) ingredients[id] = t; else stations[kind] = t;
    }
    // Scene references are assigned and saved by the editor Setup command.
    public GameObject[] ingredientObjects = new GameObject[6];
    public GameObject[] stationObjects = new GameObject[5];
    public CharacterController playerController;
    public Camera playerCamera;

    // Initialize gameplay using existing scene objects; no geometry is created at runtime.
    void Start()
    {
        controller = playerController; player = controller.transform;
        cam = playerCamera; eye = cam.transform;
        seed = Random.Range(1, 999999); var rng = new System.Random(seed);
        for (int i = 0; i < N; i++) blocked[i, 0] = blocked[i, N - 1] = blocked[0, i] = blocked[N - 1, i] = true;
        for (int i = 0; i < 6; i++) blocked[i + 3, 10] = true;
        for (int x = 5; x <= 6; x++) for (int z = 5; z <= 6; z++) blocked[x, z] = true;
        // Shuffle shelf indices, then move each existing ingredient to its assigned shelf.
        int[] order = { 0, 1, 2, 3, 4, 5 };
        for (int i = order.Length - 1; i > 0; i--) { int j = rng.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
        for (int i = 0; i < 6; i++)
        {
            int id = order[i]; var c = new Vector2Int(i + 3, 10);
            var o = ingredientObjects[id]; o.transform.position = Pos(c) + Vector3.up * 1.55f;
            Register(o, Kind.Ingredient, names[id], c + Vector2Int.down, id);
        }
        // Register the five fixed stations and their approach cells for BFS.
        for (int i = 0; i < stationObjects.Length; i++)
        {
            var o = stationObjects[i]; var c = Cell(o.transform.position); blocked[c.x, c.y] = true;
            Register(o, (Kind)(i + 1), o.name, c + Vector2Int.up);
        }
        Physics.SyncTransforms();
        Lock(); CheckReachability();
    }
    // Hide and lock the mouse cursor for first-person camera control.
    void Lock() { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
    // BFS checks that every interaction target has a reachable approach cell.
    // Breadth-first search visits every reachable cell from the player spawn.
    void CheckReachability()
    {
        var start = Cell(player.position); var seen = new HashSet<Vector2Int> { start };
        // A FIFO queue processes cells in increasing distance from the starting cell.
        var q = new Queue<Vector2Int>(); q.Enqueue(start);
        // Only allow four cardinal directions, not diagonal movement.
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        // Skip out-of-bounds, blocked and already visited neighbors; enqueue each new free cell once.
        while (q.Count > 0) { var c = q.Dequeue(); foreach (var d in dirs) { var n = c + d; if (n.x < 0 || n.y < 0 || n.x >= N || n.y >= N || blocked[n.x, n.y] || !seen.Add(n)) continue; q.Enqueue(n); } }
        // Report unreachable approach cells in the Console; this check does not regenerate the layout.
        foreach (var t in targets.Values) if (!seen.Contains(t.approach)) Debug.LogWarning("Unreachable approach: " + t.label);
    }
    // Cast a ray from the camera forward up to three units; return a registered target only if the first hit matches.
    Target LookTarget() { if (Physics.Raycast(cam.transform.position, cam.transform.forward, out var hit, 3f, ~0, QueryTriggerInteraction.Ignore) && targets.TryGetValue(hit.collider, out var t)) return t; return null; }
    // Unity calls Update every frame; read controls and handle movement, camera rotation and interactions.
    void Update()
    {
        float x = 0, z = 0, mx = 0, my = 0; bool use = false, restart = false, escape = false, click = false, toggle = false;
#if ENABLE_INPUT_SYSTEM
        // Read the newer Unity Input System; wasPressedThisFrame triggers actions once per key press.
        var k=Keyboard.current;var m=Mouse.current;if(k!=null){x=(k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0);z=(k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0);use=k.eKey.wasPressedThisFrame;restart=k.rKey.wasPressedThisFrame;escape=k.escapeKey.wasPressedThisFrame;toggle=k.bKey.wasPressedThisFrame;}if(m!=null){var d=m.delta.ReadValue();mx=d.x*.12f;my=d.y*.12f;click=m.leftButton.wasPressedThisFrame;}
#else
        // Fallback for projects using the legacy Input Manager.
        x = Input.GetAxisRaw("Horizontal"); z = Input.GetAxisRaw("Vertical"); mx = Input.GetAxis("Mouse X") * 2; my = Input.GetAxis("Mouse Y") * 2; use = Input.GetKeyDown(KeyCode.E); restart = Input.GetKeyDown(KeyCode.R); escape = Input.GetKeyDown(KeyCode.Escape); click = Input.GetMouseButtonDown(0); toggle = Input.GetKeyDown(KeyCode.B);
#endif
        // Reload the scene to reset gameplay and reshuffle ingredients; handle cursor and journal toggles.
        if (restart) { SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex); return; }
        if (escape) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        if (click) Lock(); if (toggle) book = !book;
        // Pause movement while reading the journal; clamp pitch, normalize movement, apply downward motion and interact on E.
        if (!book && Cursor.lockState == CursorLockMode.Locked) { player.Rotate(0, mx, 0); pitch = Mathf.Clamp(pitch - my, -80, 80); eye.localRotation = Quaternion.Euler(pitch, 0, 0); controller.Move(((player.right * x + player.forward * z).normalized * 4.5f + Vector3.down * 4) * Time.deltaTime); if (use) Interact(LookTarget()); }
    }
    // Restore all ingredient objects and clear brewing progress after a failed attempt.
    void ResetBrew()
    {
        foreach (var t in ingredients) t.obj.SetActive(true);
        added.Clear(); preparations.Clear(); held = -1; preparation = 0; mixes = 0; poured = false; invalidOrder = false;
    }
    // Decode preparation flags: 0 raw, 1 sliced, 2 heated, 3 both.
    string PrepName(int p) { return p == 0 ? "raw" : p == 1 ? "sliced" : p == 2 ? "heated" : "sliced and heated"; }
    // Dispatch the action according to the target type without revealing the correct recipe step.
    void Interact(Target t)
    {
        // Ignore further brewing actions once the level is complete.
        if (phase == Phase.Complete) return;
        if (t == null) { feedback = "Nothing within reach."; return; }
        // Each case implements the behavior of a different interactable object.
        switch (t.kind)
        {
            // Allow one held ingredient at a time; hide the collected object from its shelf.
            case Kind.Ingredient:
                if (held >= 0) { feedback = "Your hands are full."; break; }
                held = t.ingredient; preparation = 0; t.obj.SetActive(false); feedback = "Collected " + names[held] + "."; break;
            // Allow base liquid only once and before ingredients or stirring.
            case Kind.Water:
                if (poured) { feedback = "Base liquid already poured."; break; }
                if (added.Count > 0 || mixes > 0) { feedback = "The mixture is already in progress."; break; }
                poured = true; feedback = "Base liquid poured."; break;
            // Apply cutting or heating to the held ingredient.
            case Kind.Cut:
            case Kind.Heat:
                if (held < 0) { feedback = "Nothing to prepare."; break; }
                // Bitwise OR preserves existing preparation flags; cutting and heating can both be recorded.
                int flag = t.kind == Kind.Cut ? 1 : 2; preparation |= flag;
                feedback = names[held] + ": " + PrepName(preparation) + "."; break;
            // With an ingredient, add it to the mixture; with empty hands, stir instead.
            case Kind.Pot:
                // Record ingredient order and preparation; flag incorrect timing and reset the stirring count.
                if (held >= 0) { if (!poured || mixes > 0) invalidOrder = true; added.Add(held); preparations.Add(preparation); feedback = "Added " + names[held] + "."; held = -1; preparation = 0; mixes = 0; }
                else { mixes++; feedback = "Stirred the mixture."; }
                break;
            // Validate the whole potion only when the player serves it.
            case Kind.Serve:
                // First check overall conditions: correct timing, base liquid, empty hands, three ingredients and three stirs.
                bool correct = !invalidOrder && poured && held < 0 && added.Count == 3 && mixes == 3;
                // Then check exact ingredient order and preparation: heated Ember Root, sliced Nightbell Leaves, raw Sun Honey.
                if (correct) correct = added[0] == 0 && added[1] == 1 && added[2] == 2 && preparations[0] == 2 && preparations[1] == 1 && preparations[2] == 0;
                // Switch to the completed state on success; otherwise restore ingredients for another attempt.
                if (correct) { phase = Phase.Complete; feedback = "Ember Tonic complete! Missing page restored."; }
                else { ResetBrew(); feedback = "The potion failed. Your ingredients have been restored. Try again."; }
                break;
        }
    }
    // Draw the immediate-mode HUD and journal; no separate Canvas is required.
    void OnGUI()
    {
        // Limit HUD width to fit the screen.
        float w = Mathf.Min(Screen.width - 24, 680);
        GUI.Box(new Rect(12, 12, w, 125), "THE ALCHEMIST'S MISSING PAGES — FIRST PERSON");
        GUI.Label(new Rect(24, 37, w - 24, 22), "WASD / mouse | E interact | B journal | R restart");
        GUI.Label(new Rect(24, 59, w - 24, 22), "Held: " + (held < 0 ? "None" : names[held] + " (" + PrepName(preparation) + ")") + " | Stirs: " + mixes);
        GUI.Label(new Rect(24, 81, w - 24, 48), feedback, new GUIStyle(GUI.skin.label) { wordWrap = true });
        // Display the damaged recipe clue instead of the crosshair while the journal is open.
        if (book)
        {
            float bw = Mathf.Min(Screen.width - 32, 540); float bh = 230; float bx = (Screen.width - bw) / 2; float by = (Screen.height - bh) / 2;
            GUI.Box(new Rect(bx, by, bw, bh), "Damaged journal — Ember Tonic");
            GUI.Label(new Rect(bx + 16, by + 30, bw - 32, bh - 40), "Pour the base liquid.\nEmber Root — HEAT it, then into the pot.\nNightbell Leaves — ~~~~~~~ (the ink has run).\nSun Honey, just as it is.\nMix three times, then serve.\nThe order matters!\n\nB — close journal", new GUIStyle(GUI.skin.label) { wordWrap = true }); return;
        }
        // Draw the crosshair at the center of the screen.
        GUI.Label(new Rect(Screen.width / 2f - 6, Screen.height / 2f - 12, 20, 24), "+");
        // Display only the currently targeted object name, preventing overlapping shelf labels.
        var t = LookTarget(); if (t != null) GUI.Box(new Rect(Screen.width / 2f - 125, Screen.height / 2f + 24, 250, 30), "Press E — " + t.label);
    }
}
