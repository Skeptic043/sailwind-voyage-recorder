using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace VoyageRecorder
{
    /// <summary>
    /// Native Sailwind-style parchment page menu for Chartroom Voyages:
    /// Home hub, paginated Races & Leaderboards (5/page, current world first), Worlds & Shared Voyages,
    /// Course/World detail pages pinned onto the physical harbor board (and resumed directly when clicking the
    /// board), full Description reader, editable Voyage + World naming with word filter, and subtle GitHub button.
    /// </summary>
    internal sealed class VoyageBoardUI : MonoBehaviour
    {
        private enum PageKind { Home, Races, CourseDetail, CourseDescription, Worlds, WorldDetail, ConfirmPublish, Account }
        private enum EditField { None, VoyageName, WorldName }

        private const float MaxButtonText = .0125f;
        private const float PaperWidth = 6.2f, PaperHeight = 4.4f, PaperScreenHeight = 1.07f, PaperScreenWidth = 1.05f;
        private const float PageDistance = 1.3f + 2.4f * .5f;
        private const float TargetDepth = .035f;
        private const int RacesPerPage = 7;
        private const int WorldsPerPage = 7;
        private const int RunsPerPage = 5;
        private const int ChartTexW = 480, ChartTexH = 330;

        private static readonly Color Ink = new Color(.03f, .015f, .008f, 1f);
        private static readonly Color SubInk = new Color(.10f, .055f, .025f, 1f);
        private static readonly Color AccentInk = new Color(.42f, .05f, .02f, 1f);
        private static readonly FieldInfo ChoiceUiField = AccessTools.Field(typeof(StartMenu), "chooseIslandUI");

        private static Mesh unitQuad;
        private static Mesh UnitQuad
        {
            get
            {
                if (unitQuad != null) return unitQuad;
                unitQuad = new Mesh { name = "VoyageBoardQuad" };
                unitQuad.vertices = new[]
                {
                    new Vector3(-.5f, -.5f, 0f), new Vector3(.5f, -.5f, 0f),
                    new Vector3(.5f, .5f, 0f), new Vector3(-.5f, .5f, 0f)
                };
                unitQuad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                unitQuad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                unitQuad.RecalculateNormals();
                return unitQuad;
            }
        }

        private sealed class PendingPublish
        {
            public bool IsRaceRun;
            public string CourseId;
            public string CourseName;
            public string VoyageName;
            public bool CreatesNewWorld;
            public string WorldName;
            public VoyageExport.ExportResult Export;
            public string SavedPath;
            public PageKind ReturnPage;
        }

        private Plugin plugin;
        private GameObject holder;
        private Transform root;
        private GameObject buttonTemplate;
        private TextMesh titleTemplate;
        private TextMesh fontTemplate;
        private Camera uiCamera;
        private Shader flatShader;
        private Material flatFallback;
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly Dictionary<BoardButton, float> buttonWidths = new Dictionary<BoardButton, float>();
        private readonly List<BoardButton> targets = new List<BoardButton>();
        private BoardButton hovered;

        // Shared chrome
        private TextMesh titleText, subtitleText, statusText, pageText;
        private BoardButton backButton, prevButton, nextButton, closeButton, refreshButton;
        private BoardButton cornerGithubBtn;

        // Home page widgets
        private BoardButton homeRacesBtn, homeWorldsBtn, homeActiveRaceBtn, homePublishVoyageBtn, homeWebsiteBtn;
        private TextMesh homeInfoText;

        // Paginated list rows (7/page for both Races and Worlds) with aligned left / middle / right columns
        private readonly BoardButton[] listRowButtons = new BoardButton[WorldsPerPage];
        private readonly TextMesh[] listColLeft = new TextMesh[WorldsPerPage];
        private readonly TextMesh[] listColMid = new TextMesh[WorldsPerPage];
        private readonly TextMesh[] listColRight = new TextMesh[WorldsPerPage];

        // Detail page widgets (CourseDetail and WorldDetail)
        private GameObject chartQuadGo;
        private Material chartMaterial;
        private Texture2D chartTexture;
        private TextMesh chartLegendText, detailSummaryText, detailListHeaderText, detailListBodyText, detailHintText;
        private BoardButton detailReadDescBtn, detailSpoilersBtn, detailBtn1, detailBtn2, detailBtn3;

        // Full description page
        private TextMesh fullDescBodyText;

        // Confirm publish widgets (with editable Voyage Name and optional World Name)
        private TextMesh confirmBodyText;
        private BoardButton confirmVoyageNameBtn, confirmWorldNameBtn, confirmYesBtn, confirmCancelBtn;
        private EditField editingField = EditField.None;

        // Account page widgets
        private TextMesh accountBodyText;
        private BoardButton accountActionBtn, accountOpenBrowserBtn;

        // State
        private PageKind currentPage = PageKind.Home;
        private PageKind pinnedPage = PageKind.Home; // CourseDetail or WorldDetail when something is pinned on the board
        private int listPageIndex;
        private int detailListPageIndex;
        private readonly List<ChartroomCatalog.SiteCourseSummary> allCourses = new List<ChartroomCatalog.SiteCourseSummary>();
        private readonly List<ChartroomCatalog.SiteWorld> allWorlds = new List<ChartroomCatalog.SiteWorld>();
        private ChartroomCatalog.CourseBoard selectedBoard;
        private ChartroomCatalog.WorldDetail selectedWorld;
        private PendingPublish pendingPublish;
        private string statusMessage = "";
        private bool busy;
        private bool showSpoilers;
        private float lastClosedUnscaledTime = -10f;
        private Coroutine loginRoutine;
        private string pendingVerifyUrl;

        public bool IsOpen => enabled;
        internal bool CanReopenFromWorld => !enabled && (Time.unscaledTime - lastClosedUnscaledTime) >= 0.4f;

        internal void Init(Plugin owner)
        {
            plugin = owner;
            enabled = false;
        }

        public void Open(bool resumePinned = false)
        {
            if (enabled || !EnsureBuilt()) return;
            PlaceInFrontOfPlayer();
            holder.SetActive(true);
            MouseLook.ToggleMouseLookAndCursor(false);
            Refs.SetPlayerControl(false);
            GameState.wasInSettingsMenu = true;
            enabled = true;
            editingField = EditField.None;
            statusMessage = "";
            if (!busy) pendingPublish = null;
            currentPage = PageKind.Home;

            Refresh();
            LoadCatalog(forceRefresh: false);
        }

        public void Close()
        {
            if (!enabled) return;
            enabled = false;
            editingField = EditField.None;
            lastClosedUnscaledTime = Time.unscaledTime;
            CancelLogin();
            if (hovered != null) hovered.Hovered = false;
            hovered = null;
            if (holder != null) holder.SetActive(false);
            MouseLook.ToggleMouseLookAndCursor(true);
            Refs.SetPlayerControl(true);
            StartCoroutine(ClearSettingsFlag());
        }

        private static IEnumerator ClearSettingsFlag()
        {
            yield return new WaitForEndOfFrame();
            GameState.wasInSettingsMenu = false;
        }

        private void Update()
        {
            if (GameState.currentlyLoading || holder == null) { Close(); return; }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                Close();
                return;
            }

            if (editingField != EditField.None && currentPage == PageKind.ConfirmPublish && pendingPublish != null)
                ReadNameInput();

            float wheel = Input.GetAxis("Mouse ScrollWheel");
            if (wheel > 0f) ChangePage(-1);
            else if (wheel < 0f) ChangePage(1);

            Point();
        }

        private void ReadNameInput()
        {
            string before = editingField == EditField.WorldName ? (pendingPublish.WorldName ?? "") : (pendingPublish.VoyageName ?? "");
            string cur = before;
            EditField beforeField = editingField;
            foreach (char ch in Input.inputString)
            {
                if (ch == '\b') { if (cur.Length > 0) cur = cur.Substring(0, cur.Length - 1); }
                else if (ch == '\n' || ch == '\r') editingField = EditField.None;
                else if (!char.IsControl(ch) && cur.Length < 48) cur += ch;
            }
            if (cur != before || editingField != beforeField)
            {
                if (beforeField == EditField.WorldName) pendingPublish.WorldName = cur;
                else pendingPublish.VoyageName = cur;
                Refresh();
            }
        }

        private void Point()
        {
            var next = ButtonUnderPointer();
            if (next != hovered)
            {
                if (hovered != null) hovered.Hovered = false;
                hovered = next;
                if (next != null)
                {
                    next.Hovered = true;
                    var sounds = UISoundPlayer.instance;
                    if (sounds != null) sounds.PlayUISound(UISounds.buttonHover, .6f, 1f);
                }
            }
            if (next == null || !Input.GetMouseButtonDown(0)) return;
            if (next != confirmVoyageNameBtn && next != confirmWorldNameBtn) editingField = EditField.None;
            var clickSounds = UISoundPlayer.instance;
            if (clickSounds != null) clickSounds.PlayUIClickSound();
            next.OnActivate();
        }

        private BoardButton ButtonUnderPointer()
        {
            var view = uiCamera != null ? uiCamera : Camera.main;
            if (view == null) return null;
            Vector3 screen = Input.mousePosition;
            var mouse = MouseButtonPointer.instance;
            if (mouse != null && mouse.controllerPointer != null && mouse.controllerPointer.gameObject.activeInHierarchy)
                screen = view.WorldToScreenPoint(mouse.controllerPointer.position);
            var ray = view.ScreenPointToRay(screen);
            Vector3 near = root.InverseTransformPoint(ray.origin);
            Vector3 far = root.InverseTransformPoint(ray.origin + ray.direction);
            if (far.z - near.z <= 1e-5f) return null;
            Vector2 point = Vector3.LerpUnclamped(near, far, (TargetDepth - near.z) / (far.z - near.z));
            for (int i = targets.Count - 1; i >= 0; i--)
            {
                var target = targets[i];
                if (!target.unclickable && target.gameObject.activeInHierarchy && target.Area().Contains(point)) return target;
            }
            return null;
        }

        // Silent background data loading (native UnityWebRequest coroutines — zero Mono thread/socket leaks)

        private void LoadCatalog(bool forceRefresh)
        {
            if (busy || plugin?.SiteClient == null) return;
            busy = true;
            string currentWorld = plugin.CurrentWorldKey();
            StartCoroutine(plugin.SiteClient.FetchCatalog(forceRefresh, (worlds, courses, err) =>
            {
                busy = false;
                if (err != null)
                {
                    statusMessage = "Could not load site data: " + Trim(err, 65);
                    Refresh();
                    return;
                }
                var sortedCourses = new List<ChartroomCatalog.SiteCourseSummary>(courses);
                sortedCourses.Sort((a, b) =>
                {
                    bool aCur = string.Equals(a.World, currentWorld, StringComparison.OrdinalIgnoreCase);
                    bool bCur = string.Equals(b.World, currentWorld, StringComparison.OrdinalIgnoreCase);
                    if (aCur != bCur) return aCur ? -1 : 1;
                    int runsCmp = b.Runs.CompareTo(a.Runs);
                    return runsCmp != 0 ? runsCmp : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
                var sortedWorlds = new List<ChartroomCatalog.SiteWorld>(worlds);
                sortedWorlds.Sort((a, b) =>
                {
                    bool aCur = string.Equals(a.Key, currentWorld, StringComparison.OrdinalIgnoreCase);
                    bool bCur = string.Equals(b.Key, currentWorld, StringComparison.OrdinalIgnoreCase);
                    if (aCur != bCur) return aCur ? -1 : 1;
                    return b.Voyages.CompareTo(a.Voyages);
                });
                allCourses.Clear();
                allCourses.AddRange(sortedCourses);
                allWorlds.Clear();
                allWorlds.AddRange(sortedWorlds);
                Refresh();
            }));
        }

        private void OpenCourseDetail(string courseId)
        {
            if (busy || plugin?.SiteClient == null) return;
            busy = true;
            StartCoroutine(plugin.SiteClient.FetchCourseBoard(courseId, false, (board, err) =>
            {
                busy = false;
                if (err != null) { statusMessage = "Could not load board: " + Trim(err, 65); Refresh(); return; }
                if (board == null) { statusMessage = "Course board could not be read."; Refresh(); return; }
                selectedBoard = board;
                pinnedPage = PageKind.CourseDetail;
                showSpoilers = false;
                detailListPageIndex = 0;
                currentPage = PageKind.CourseDetail;
                statusMessage = "";
                UploadAndPinChart(ChartPreview.RenderCourse(board, ChartTexW, ChartTexH,
                    plugin.CurrentPlayerGlobe()?.z, plugin.CurrentPlayerGlobe()?.x, showSpoilers: false));
                Refresh();
            }));
        }

        private void OpenWorldDetail(string worldKey)
        {
            if (busy || plugin?.SiteClient == null) return;
            busy = true;
            StartCoroutine(plugin.SiteClient.FetchWorldDetail(worldKey, true, (world, err) =>
            {
                busy = false;
                if (err != null) { statusMessage = "Could not load world: " + Trim(err, 65); Refresh(); return; }
                if (world == null) { statusMessage = "World page could not be read."; Refresh(); return; }
                selectedWorld = world;
                pinnedPage = PageKind.WorldDetail;
                showSpoilers = false;
                detailListPageIndex = 0;
                currentPage = PageKind.WorldDetail;
                statusMessage = "";
                UploadAndPinChart(ChartPreview.RenderWorld(world, ChartTexW, ChartTexH, showSpoilers: false));
                Refresh();
            }));
        }

        private void OnToggleSpoilers()
        {
            showSpoilers = !showSpoilers;
            if (currentPage == PageKind.CourseDetail && selectedBoard != null)
            {
                UploadAndPinChart(ChartPreview.RenderCourse(selectedBoard, ChartTexW, ChartTexH,
                    plugin.CurrentPlayerGlobe()?.z, plugin.CurrentPlayerGlobe()?.x, showSpoilers));
            }
            else if (currentPage == PageKind.WorldDetail && selectedWorld != null)
            {
                UploadAndPinChart(ChartPreview.RenderWorld(selectedWorld, ChartTexW, ChartTexH, showSpoilers));
            }
            Refresh();
        }

        private void UploadAndPinChart(byte[] rgba)
        {
            if (chartMaterial == null || rgba == null) return;
            if (chartTexture == null)
            {
                chartTexture = new Texture2D(ChartTexW, ChartTexH, TextureFormat.RGBA32, mipChain: false);
                chartTexture.filterMode = FilterMode.Bilinear;
                chartTexture.wrapMode = TextureWrapMode.Clamp;
            }
            chartTexture.LoadRawTextureData(rgba);
            chartTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            chartMaterial.mainTexture = chartTexture;
            chartMaterial.color = Color.white;
            CapitalBoards.PinChartTexture(chartTexture);
        }

        // Actions & publish confirmation

        private void OnToggleTrackRace()
        {
            if (selectedBoard == null) return;
            if (plugin.ActiveRace.Course != null && plugin.ActiveRace.Course.Id == selectedBoard.Id && plugin.ActiveRace.Active)
                plugin.StopTrackingRace();
            else
                plugin.StartTrackingRace(selectedBoard);
            Refresh();
        }

        private void PreparePublishVoyage()
        {
            if (busy) return;
            try
            {
                var exported = plugin.ExportCurrentVoyage(raceStretchOnly: false, name: "Voyage", out string savedPath);
                bool isScrambled = exported.World != null && exported.World.Str("kind") == "scrambled";
                bool createsNewWorld = isScrambled && !plugin.SiteClient.IsWorldPublished(exported.WorldKey);
                pendingPublish = new PendingPublish
                {
                    IsRaceRun = false,
                    VoyageName = "My Voyage",
                    CreatesNewWorld = createsNewWorld,
                    WorldName = createsNewWorld ? plugin.CurrentWorldFriendlyName() : "",
                    Export = exported,
                    SavedPath = savedPath,
                    ReturnPage = currentPage
                };
                editingField = EditField.None;
                currentPage = PageKind.ConfirmPublish;
                statusMessage = "";
                Refresh();
            }
            catch (Exception ex)
            {
                statusMessage = Trim(ex.Message, 75);
                Refresh();
            }
        }

        private void PrepareSubmitRaceRun()
        {
            if (selectedBoard == null || busy) return;
            try
            {
                var exported = plugin.ExportCurrentVoyage(raceStretchOnly: true, name: selectedBoard.Name, out string savedPath);
                pendingPublish = new PendingPublish
                {
                    IsRaceRun = true,
                    CourseId = selectedBoard.Id,
                    CourseName = selectedBoard.Name,
                    VoyageName = selectedBoard.Name,
                    CreatesNewWorld = false,
                    Export = exported,
                    SavedPath = savedPath,
                    ReturnPage = PageKind.CourseDetail
                };
                editingField = EditField.None;
                currentPage = PageKind.ConfirmPublish;
                statusMessage = "";
                Refresh();
            }
            catch (Exception ex)
            {
                statusMessage = Trim(ex.Message, 75);
                Refresh();
            }
        }

        private void ExecuteConfirmedPublish()
        {
            if (pendingPublish == null || busy) return;
            editingField = EditField.None;

            string chosenVoyageName = string.IsNullOrWhiteSpace(pendingPublish.VoyageName)
                ? (pendingPublish.IsRaceRun ? pendingPublish.CourseName : "Voyage")
                : pendingPublish.VoyageName.Trim();

            if (!pendingPublish.IsRaceRun && !NameFilter.IsAllowed(chosenVoyageName, out string vErr))
            {
                statusMessage = vErr;
                Refresh();
                return;
            }

            string chosenWorldName = pendingPublish.CreatesNewWorld ? (pendingPublish.WorldName ?? "").Trim() : "";
            if (pendingPublish.CreatesNewWorld && !string.IsNullOrEmpty(chosenWorldName) && !NameFilter.IsAllowed(chosenWorldName, out string wErr))
            {
                statusMessage = wErr;
                Refresh();
                return;
            }

            var job = pendingPublish;

            VoyageExport.ExportResult exported;
            string savedPath;
            try
            {
                exported = plugin.ExportCurrentVoyage(raceStretchOnly: job.IsRaceRun, name: chosenVoyageName, out savedPath);
            }
            catch (Exception ex)
            {
                pendingPublish = null;
                currentPage = job.ReturnPage;
                statusMessage = Trim(ex.Message, 75);
                Refresh();
                return;
            }

            string body = job.IsRaceRun
                ? VoyageExport.EnterRaceIssueBody(job.CourseId, exported.Json, includeInHeatmap: true)
                : VoyageExport.ShareVoyageIssueBody(exported.Json);
            string title = job.IsRaceRun ? ("Enter race: " + job.CourseName) : chosenVoyageName;
            string label = job.IsRaceRun ? "enter-race" : "share-voyage";
            string fallbackUrl = job.IsRaceRun ? VoyageExport.EnterRaceFormUrl(job.CourseId) : VoyageExport.ShareVoyageFormUrl();
            bool canDirect = plugin.SiteClient.IsSignedIn && body.Length <= VoyageExport.MaxInlineIssueBytes;

            // If this voyage will create a new Scrambled Seas world and the user named it, publish the world first.
            string worldIssueBody = (canDirect && job.CreatesNewWorld && !string.IsNullOrWhiteSpace(chosenWorldName))
                ? VoyageExport.FeatureWorldIssueBody(chosenWorldName, exported.World)
                : null;

            if (canDirect)
            {
                busy = true;
                statusMessage = "";
                Refresh();
                StartCoroutine(SubmitRoutine(job, chosenVoyageName, chosenWorldName, worldIssueBody, title, body, label, fallbackUrl, savedPath));
            }
            else
            {
                pendingPublish = null;
                currentPage = job.ReturnPage;
                plugin.OpenBrowserFallback(fallbackUrl, savedPath);
                statusMessage = "Saved .voyage.json and opened the browser form.";
                Plugin.Notify("Saved .voyage.json for browser upload");
                Refresh();
            }
        }

        private IEnumerator SubmitRoutine(PendingPublish job, string chosenVoyageName, string chosenWorldName, string worldIssueBody,
            string title, string body, string label, string fallbackUrl, string savedPath)
        {
            if (!string.IsNullOrEmpty(worldIssueBody))
                yield return plugin.SiteClient.SubmitIssue("Publish world: " + chosenWorldName, worldIssueBody, "feature-world", _ => { });

            ChartroomClient.SubmitResult result = null;
            yield return plugin.SiteClient.SubmitIssue(title, body, label, r => result = r);
            busy = false;
            if (result != null && result.Ok)
            {
                statusMessage = "";
                Plugin.Notify(job.IsRaceRun ? "Race run submitted to Chartroom Voyages" : ("Published \"" + chosenVoyageName + "\" to Chartroom Voyages"));
                if (currentPage == PageKind.ConfirmPublish && pendingPublish == job)
                {
                    pendingPublish = null;
                    currentPage = job.ReturnPage;
                }
            }
            else
            {
                statusMessage = "Direct upload failed: " + Trim(result?.Error ?? "unknown error", 55);
                plugin.OpenBrowserFallback(fallbackUrl, savedPath);
            }
            Refresh();
        }

        private void OnAccountAction()
        {
            if (plugin.SiteClient.IsSignedIn)
            {
                plugin.SiteClient.SignOut();
                statusMessage = "Signed out of GitHub.";
                Refresh();
                return;
            }
            string clientId = plugin.EffectiveGitHubClientId;
            if (string.IsNullOrEmpty(clientId))
            {
                statusMessage = "Set GitHub OAuth Client ID in BepInEx Config Manager first.";
                Refresh();
                return;
            }
            CancelLogin();
            busy = true;
            Refresh();
            loginRoutine = StartCoroutine(plugin.SiteClient.DeviceLoginFlow(clientId,
                code =>
                {
                    pendingVerifyUrl = code.VerificationUri;
                    statusMessage = "Enter code  " + code.UserCode + "  at github.com/login/device";
                    try { Application.OpenURL(code.VerificationUri); } catch { }
                    Refresh();
                },
                (login, err) =>
                {
                    busy = false;
                    loginRoutine = null;
                    pendingVerifyUrl = null;
                    if (err != null) statusMessage = "Sign-in failed: " + Trim(err, 65);
                    else
                    {
                        statusMessage = "Signed in as @" + login;
                        Plugin.Notify("Signed in to GitHub as @" + login);
                    }
                    Refresh();
                }));
        }

        private void CancelLogin()
        {
            if (loginRoutine != null)
            {
                StopCoroutine(loginRoutine);
                loginRoutine = null;
            }
            pendingVerifyUrl = null;
        }

        // Navigation & rendering

        private void Back()
        {
            editingField = EditField.None;
            if (currentPage == PageKind.ConfirmPublish)
            {
                currentPage = pendingPublish?.ReturnPage ?? PageKind.Home;
                pendingPublish = null;
            }
            else if (currentPage == PageKind.CourseDescription) currentPage = PageKind.CourseDetail;
            else if (currentPage == PageKind.CourseDetail) currentPage = PageKind.Races;
            else if (currentPage == PageKind.WorldDetail) currentPage = PageKind.Worlds;
            else currentPage = PageKind.Home;
            statusMessage = "";
            Refresh();
        }

        private void ChangePage(int delta)
        {
            if (currentPage == PageKind.Races)
            {
                int total = Math.Max(1, (allCourses.Count + RacesPerPage - 1) / RacesPerPage);
                int next = Mathf.Clamp(listPageIndex + delta, 0, total - 1);
                if (next != listPageIndex) { listPageIndex = next; Refresh(); }
            }
            else if (currentPage == PageKind.Worlds)
            {
                int total = Math.Max(1, (allWorlds.Count + WorldsPerPage - 1) / WorldsPerPage);
                int next = Mathf.Clamp(listPageIndex + delta, 0, total - 1);
                if (next != listPageIndex) { listPageIndex = next; Refresh(); }
            }
            else if (currentPage == PageKind.CourseDetail && selectedBoard != null)
            {
                int total = Math.Max(1, (selectedBoard.Runs.Count + RunsPerPage - 1) / RunsPerPage);
                int next = Mathf.Clamp(detailListPageIndex + delta, 0, total - 1);
                if (next != detailListPageIndex) { detailListPageIndex = next; Refresh(); }
            }
            else if (currentPage == PageKind.WorldDetail && selectedWorld != null)
            {
                int total = Math.Max(1, (selectedWorld.VoyageList.Count + RunsPerPage - 1) / RunsPerPage);
                int next = Mathf.Clamp(detailListPageIndex + delta, 0, total - 1);
                if (next != detailListPageIndex) { detailListPageIndex = next; Refresh(); }
            }
        }

        private string WorldDisplayName(string worldKey)
        {
            if (string.Equals(worldKey, "vanilla", StringComparison.OrdinalIgnoreCase)) return "Vanilla Sailwind";
            foreach (var w in allWorlds)
                if (string.Equals(w.Key, worldKey, StringComparison.OrdinalIgnoreCase)) return w.Name;
            if (string.Equals(worldKey, plugin.CurrentWorldKey(), StringComparison.OrdinalIgnoreCase))
                return plugin.CurrentWorldFriendlyName();
            return "Scrambled Seas";
        }

        private static string CourseLegend(ChartroomCatalog.CourseBoard board)
        {
            var parts = new List<string>();
            if (board.Start != null) parts.Add("Green: Start");
            if (board.Checkpoints.Count > 0) parts.Add("Gold: Checkpoint");
            if (board.Finish != null) parts.Add("Red: Finish");
            return string.Join(" · ", parts.ToArray());
        }

        private void OnRefreshClicked()
        {
            if (currentPage == PageKind.CourseDetail && selectedBoard != null)
            {
                string id = selectedBoard.Id;
                busy = true;
                StartCoroutine(plugin.SiteClient.FetchCourseBoard(id, forceRefresh: true, (board, err) =>
                {
                    busy = false;
                    if (err != null) statusMessage = "Could not refresh board: " + Trim(err, 60);
                    else if (board != null)
                    {
                        selectedBoard = board;
                        UploadAndPinChart(ChartPreview.RenderCourse(board, ChartTexW, ChartTexH,
                            plugin.CurrentPlayerGlobe()?.z, plugin.CurrentPlayerGlobe()?.x));
                    }
                    Refresh();
                }));
            }
            else if (currentPage == PageKind.WorldDetail && selectedWorld != null)
            {
                OpenWorldDetail(selectedWorld.Key);
            }
            else
            {
                LoadCatalog(forceRefresh: true);
            }
        }

        private void Refresh()
        {
            if (holder == null) return;
            HideAllPageWidgets();

            string currentWorld = plugin.CurrentWorldKey();
            bool hasActiveRace = plugin.ActiveRace.Course != null;
            bool isHome = currentPage == PageKind.Home;

            SetVisible(backButton, !isHome);
            SetVisible(refreshButton, isHome || currentPage == PageKind.Races || currentPage == PageKind.Worlds || currentPage == PageKind.CourseDetail || currentPage == PageKind.WorldDetail);
            SetVisible(cornerGithubBtn, isHome);
            if (isHome)
                SetText(cornerGithubBtn, plugin.SiteClient.IsSignedIn ? ("@" + Trim(plugin.SiteClient.SignedInUser, 14)) : "GitHub", Ink);

            statusText.text = statusMessage ?? "";

            if (isHome)
            {
                titleText.text = "Chartroom Voyages";
                subtitleText.text = plugin.ActiveRace.StatusSummary(plugin.CurrentGameHours);

                SetVisible(homeRacesBtn, true);
                SetText(homeRacesBtn, "Races & Leaderboards (" + allCourses.Count + ")", Ink);

                SetVisible(homeWorldsBtn, true);
                SetText(homeWorldsBtn, "Worlds & Voyages (" + allWorlds.Count + ")", Ink);

                SetVisible(homeActiveRaceBtn, hasActiveRace);
                if (hasActiveRace) SetText(homeActiveRaceBtn, "Active Race: " + Trim(plugin.ActiveRace.Course.Name, 30), AccentInk);

                SetVisible(homePublishVoyageBtn, true);
                SetText(homePublishVoyageBtn, "Publish Current Voyage", Ink);

                SetVisible(homeWebsiteBtn, true);

                if (!plugin.SiteClient.IsSignedIn)
                {
                    homeInfoText.gameObject.SetActive(true);
                    homeInfoText.text = "Sign in to GitHub (bottom-left) to upload races and voyages in-game.";
                }

                SetVisible(prevButton, false);
                SetVisible(nextButton, false);
                pageText.text = "";
            }
            else if (currentPage == PageKind.Races)
            {
                titleText.text = "Races & Leaderboards";
                subtitleText.text = "Current world listed first · scroll or use < > to turn pages";
                int totalPages = Math.Max(1, (allCourses.Count + RacesPerPage - 1) / RacesPerPage);
                listPageIndex = Mathf.Clamp(listPageIndex, 0, totalPages - 1);
                int start = listPageIndex * RacesPerPage;
                for (int i = 0; i < RacesPerPage; i++)
                {
                    int idx = start + i;
                    if (idx < allCourses.Count)
                    {
                        var c = allCourses[idx];
                        SetVisible(listRowButtons[i], true);
                        bool isCur = string.Equals(c.World, currentWorld, StringComparison.OrdinalIgnoreCase);
                        string runsLabel = c.Runs == 1 ? "1 run" : (c.Runs + " runs");
                        string worldLabel = isCur ? "Current World" : Trim(WorldDisplayName(c.World), 18);
                        string activeTag = plugin.ActiveRace.Course != null && plugin.ActiveRace.Course.Id == c.Id ? " [ACTIVE]" : "";
                        SetRowColumns(i, Trim(c.Name, 24) + activeTag, worldLabel, isCur ? AccentInk : SubInk, runsLabel);
                    }
                }
                SetVisible(prevButton, totalPages > 1 && listPageIndex > 0);
                SetVisible(nextButton, totalPages > 1 && listPageIndex < totalPages - 1);
                pageText.text = totalPages > 1 ? ("Page " + (listPageIndex + 1) + " / " + totalPages) : "";
            }
            else if (currentPage == PageKind.Worlds)
            {
                titleText.text = "Worlds & Voyages";
                subtitleText.text = "Select a world to view its heatmap and shared routes";
                int totalPages = Math.Max(1, (allWorlds.Count + WorldsPerPage - 1) / WorldsPerPage);
                listPageIndex = Mathf.Clamp(listPageIndex, 0, totalPages - 1);
                int start = listPageIndex * WorldsPerPage;
                for (int i = 0; i < WorldsPerPage; i++)
                {
                    int idx = start + i;
                    if (idx < allWorlds.Count)
                    {
                        var w = allWorlds[idx];
                        SetVisible(listRowButtons[i], true);
                        bool isCurrent = string.Equals(w.Key, currentWorld, StringComparison.OrdinalIgnoreCase);
                        string vLabel = w.Voyages == 1 ? "1 voyage" : (w.Voyages + " voyages");
                        SetRowColumns(i, Trim(w.Name, 28), isCurrent ? "Current World" : "", AccentInk, vLabel);
                    }
                }
                SetVisible(prevButton, totalPages > 1 && listPageIndex > 0);
                SetVisible(nextButton, totalPages > 1 && listPageIndex < totalPages - 1);
                pageText.text = totalPages > 1 ? ("Page " + (listPageIndex + 1) + " / " + totalPages) : "";
            }
            else if (currentPage == PageKind.CourseDetail && selectedBoard != null)
            {
                titleText.text = Trim(selectedBoard.Name, 36);
                string orderLabel = selectedBoard.Ordered ? "Ordered" : "Any order";
                subtitleText.text = WorldDisplayName(selectedBoard.World) + "  ·  " + selectedBoard.Checkpoints.Count + " checkpoints (" + orderLabel + ")" +
                    (string.IsNullOrEmpty(selectedBoard.Author) ? "" : ("  ·  by " + selectedBoard.Author));

                chartQuadGo.SetActive(true);
                string legend = CourseLegend(selectedBoard);
                chartLegendText.gameObject.SetActive(!string.IsNullOrEmpty(legend));
                chartLegendText.text = legend;

                detailSummaryText.gameObject.SetActive(true);
                bool trackingThis = plugin.ActiveRace.Course != null && plugin.ActiveRace.Course.Id == selectedBoard.Id;
                string desc = selectedBoard.Description ?? "";
                detailSummaryText.text = trackingThis
                    ? plugin.ActiveRace.StatusSummary(plugin.CurrentGameHours)
                    : Wrap(string.IsNullOrEmpty(desc) ? "No description provided." : desc, 46, 3);

                bool hasLongDesc = !string.IsNullOrWhiteSpace(desc) && desc.Length > 110;
                SetVisible(detailReadDescBtn, hasLongDesc || !string.IsNullOrWhiteSpace(selectedBoard.HonourRule));

                detailListHeaderText.gameObject.SetActive(true);
                detailListHeaderText.text = selectedBoard.Runs.Count > 0 ? "— Leaderboard —" : "— Leaderboard (no runs yet) —";

                detailListBodyText.gameObject.SetActive(true);
                int totalPages = Math.Max(1, (selectedBoard.Runs.Count + RunsPerPage - 1) / RunsPerPage);
                detailListPageIndex = Mathf.Clamp(detailListPageIndex, 0, totalPages - 1);
                var lines = new List<string>();
                int start = detailListPageIndex * RunsPerPage;
                for (int i = 0; i < RunsPerPage && start + i < selectedBoard.Runs.Count; i++)
                {
                    var run = selectedBoard.Runs[start + i];
                    string time = run.GameHours.HasValue ? RaceTracker.FormatHours(run.GameHours.Value) : "-";
                    string boat = string.IsNullOrEmpty(run.Boat) ? "" : (" · " + Trim(run.Boat, 14));
                    lines.Add(string.Format("#{0}  {1}  ·  {2}{3}", run.Rank, Trim(run.Submitter, 26), time, boat));
                }
                detailListBodyText.text = lines.Count > 0 ? string.Join("\n", lines.ToArray()) : "No runs submitted yet.";

                detailHintText.gameObject.SetActive(true);
                detailHintText.text = "Track Race auto-marks start, checkpoints & finish as you sail.";

                SetVisible(detailSpoilersBtn, true);
                SetText(detailSpoilersBtn, showSpoilers ? "Show Spoilers: On" : "Show Spoilers: Off", showSpoilers ? AccentInk : Ink);

                SetVisible(detailBtn1, true);
                SetText(detailBtn1, trackingThis && plugin.ActiveRace.Active ? "Stop Tracking" : "Track Race",
                    trackingThis && plugin.ActiveRace.Active ? AccentInk : Ink);
                SetVisible(detailBtn2, true);
                SetText(detailBtn2, "Submit Run", Ink);
                SetVisible(detailBtn3, true);
                SetText(detailBtn3, "Open on Web", Ink);

                SetVisible(prevButton, totalPages > 1 && detailListPageIndex > 0);
                SetVisible(nextButton, totalPages > 1 && detailListPageIndex < totalPages - 1);
                pageText.text = totalPages > 1 ? ("Runs " + (detailListPageIndex + 1) + " / " + totalPages) : "";
            }
            else if (currentPage == PageKind.CourseDescription && selectedBoard != null)
            {
                titleText.text = Trim(selectedBoard.Name, 36);
                subtitleText.text = "Course Description & Rules";
                fullDescBodyText.gameObject.SetActive(true);
                string text = string.IsNullOrWhiteSpace(selectedBoard.Description) ? "No description provided." : selectedBoard.Description.Trim();
                if (!string.IsNullOrWhiteSpace(selectedBoard.HonourRule))
                    text += "\n\nHonour rule: " + selectedBoard.HonourRule.Trim();
                fullDescBodyText.text = WrapParagraphs(text, 64, 15);
                SetVisible(prevButton, false);
                SetVisible(nextButton, false);
                pageText.text = "";
            }
            else if (currentPage == PageKind.WorldDetail && selectedWorld != null)
            {
                titleText.text = Trim(selectedWorld.Name, 38);
                subtitleText.text = selectedWorld.Voyages == 1 ? "1 shared voyage" : (selectedWorld.Voyages + " shared voyages");

                chartQuadGo.SetActive(true);
                chartLegendText.gameObject.SetActive(false);

                detailSummaryText.gameObject.SetActive(true);
                detailSummaryText.text = Wrap(string.IsNullOrEmpty(selectedWorld.Description)
                    ? "Shared voyages recorded in this world."
                    : selectedWorld.Description, 46, 3);

                detailListHeaderText.gameObject.SetActive(true);
                detailListHeaderText.text = selectedWorld.VoyageList.Count > 0 ? "— Shared Routes —" : "— Shared Routes (none yet) —";

                detailListBodyText.gameObject.SetActive(true);
                int totalPages = Math.Max(1, (selectedWorld.VoyageList.Count + RunsPerPage - 1) / RunsPerPage);
                detailListPageIndex = Mathf.Clamp(detailListPageIndex, 0, totalPages - 1);
                var lines = new List<string>();
                int start = detailListPageIndex * RunsPerPage;
                for (int i = 0; i < RunsPerPage && start + i < selectedWorld.VoyageList.Count; i++)
                {
                    var v = selectedWorld.VoyageList[start + i];
                    string dist = v.DistanceNm.HasValue ? v.DistanceNm.Value.ToString("0.#", CultureInfo.InvariantCulture) + " nm" : "";
                    string hrs = v.Hours.HasValue ? RaceTracker.FormatHours(v.Hours.Value) : "";
                    lines.Add(string.Format("{0} · {1} · {2} {3}", Trim(v.Name, 22), Trim(v.Submitter, 18), dist, hrs).Trim());
                }
                detailListBodyText.text = lines.Count > 0 ? string.Join("\n", lines.ToArray()) : "No shared voyages listed yet.";

                SetVisible(detailSpoilersBtn, true);
                SetText(detailSpoilersBtn, showSpoilers ? "Show Spoilers: On" : "Show Spoilers: Off", showSpoilers ? AccentInk : Ink);

                SetVisible(detailBtn1, false);
                SetVisible(detailBtn2, false);
                SetVisible(detailBtn3, true);
                SetText(detailBtn3, "Open on Web", Ink);

                SetVisible(prevButton, totalPages > 1 && detailListPageIndex > 0);
                SetVisible(nextButton, totalPages > 1 && detailListPageIndex < totalPages - 1);
                pageText.text = totalPages > 1 ? ("Routes " + (detailListPageIndex + 1) + " / " + totalPages) : "";
            }
            else if (currentPage == PageKind.ConfirmPublish && pendingPublish != null)
            {
                var exp = pendingPublish.Export;
                titleText.text = pendingPublish.IsRaceRun ? "Confirm Race Submission" : "Confirm Publish Voyage";
                subtitleText.text = pendingPublish.CreatesNewWorld
                    ? "This world isn't on Chartroom Voyages yet — name both your voyage and world"
                    : "Review details before uploading to Chartroom Voyages";

                string worldName = pendingPublish.CreatesNewWorld
                    ? (string.IsNullOrWhiteSpace(pendingPublish.WorldName) ? plugin.CurrentWorldFriendlyName() : pendingPublish.WorldName.Trim())
                    : WorldDisplayName(exp.WorldKey);
                int? seed = plugin.CurrentWorldSeed();
                string duration = RaceTracker.FormatHours(Math.Max(0, exp.EndT - exp.StartT));
                string boat = string.IsNullOrEmpty(exp.Boat) ? "Unknown / ashore" : exp.Boat;
                bool canDirect = plugin.SiteClient.IsSignedIn && exp.Json.Length <= VoyageExport.MaxInlineIssueBytes - 200;
                string method = canDirect
                    ? ("1-Click via GitHub (@" + plugin.SiteClient.SignedInUser + ")")
                    : "Save .voyage.json and open browser form";

                SetVisible(confirmVoyageNameBtn, !pendingPublish.IsRaceRun);
                if (!pendingPublish.IsRaceRun)
                {
                    string display = string.IsNullOrEmpty(pendingPublish.VoyageName) ? "(click to type voyage name)" : pendingPublish.VoyageName;
                    SetText(confirmVoyageNameBtn, "Voyage Name: " + display + (editingField == EditField.VoyageName ? "_" : ""),
                        editingField == EditField.VoyageName ? AccentInk : Ink);
                }

                SetVisible(confirmWorldNameBtn, pendingPublish.CreatesNewWorld);
                if (pendingPublish.CreatesNewWorld)
                {
                    string wDisplay = string.IsNullOrEmpty(pendingPublish.WorldName) ? "(click to type world name)" : pendingPublish.WorldName;
                    SetText(confirmWorldNameBtn, "World Name: " + wDisplay + (editingField == EditField.WorldName ? "_" : ""),
                        editingField == EditField.WorldName ? AccentInk : Ink);
                }

                var infoLines = new List<string>();
                if (pendingPublish.IsRaceRun) infoLines.Add("Race:     " + pendingPublish.CourseName);
                infoLines.Add("World:    " + worldName);
                if (seed.HasValue) infoLines.Add("Seed:     " + seed.Value);
                infoLines.Add(string.Format(CultureInfo.InvariantCulture, "Track:    {0} positions · {1:0.#} nm · {2}", exp.PointCount, exp.DistanceNm, duration));
                infoLines.Add("Boat:     " + boat);
                infoLines.Add("Upload:   " + method);

                confirmBodyText.gameObject.SetActive(true);
                confirmBodyText.text = string.Join("\n", infoLines.ToArray());

                SetVisible(confirmYesBtn, true);
                SetText(confirmYesBtn, busy ? "Submitting..." : (canDirect ? "Confirm & Upload" : "Save & Open Browser"), busy ? SubInk : AccentInk);
                SetVisible(confirmCancelBtn, true);

                SetVisible(prevButton, false);
                SetVisible(nextButton, false);
                pageText.text = "";
            }
            else if (currentPage == PageKind.Account)
            {
                titleText.text = "GitHub Account";
                subtitleText.text = "Sign in to upload races and voyages in-game";
                accountBodyText.gameObject.SetActive(true);
                accountBodyText.text = plugin.SiteClient.IsSignedIn
                    ? "Signed in as @" + plugin.SiteClient.SignedInUser + ".\n\nYour token is stored locally encrypted with Windows DPAPI.\nRace runs and voyages upload in one click after confirmation."
                    : "Not signed in.\n\nLink your GitHub account once via Device Flow for 1-click\nin-game uploads, or stay signed out to use the browser form.";

                SetVisible(accountActionBtn, true);
                SetText(accountActionBtn, plugin.SiteClient.IsSignedIn ? "Sign Out" : "Sign In with GitHub", Ink);
                SetVisible(accountOpenBrowserBtn, !string.IsNullOrEmpty(pendingVerifyUrl));

                SetVisible(prevButton, false);
                SetVisible(nextButton, false);
                pageText.text = "";
            }
        }

        private void HideAllPageWidgets()
        {
            SetVisible(homeRacesBtn, false);
            SetVisible(homeWorldsBtn, false);
            SetVisible(homeActiveRaceBtn, false);
            SetVisible(homePublishVoyageBtn, false);
            SetVisible(homeWebsiteBtn, false);
            if (homeInfoText != null) homeInfoText.gameObject.SetActive(false);

            for (int i = 0; i < listRowButtons.Length; i++)
            {
                SetVisible(listRowButtons[i], false);
                if (listColLeft[i] != null) listColLeft[i].gameObject.SetActive(false);
                if (listColMid[i] != null) listColMid[i].gameObject.SetActive(false);
                if (listColRight[i] != null) listColRight[i].gameObject.SetActive(false);
            }

            if (chartQuadGo != null) chartQuadGo.SetActive(false);
            if (chartLegendText != null) chartLegendText.gameObject.SetActive(false);
            if (detailSummaryText != null) detailSummaryText.gameObject.SetActive(false);
            if (detailListHeaderText != null) detailListHeaderText.gameObject.SetActive(false);
            if (detailListBodyText != null) detailListBodyText.gameObject.SetActive(false);
            if (detailHintText != null) detailHintText.gameObject.SetActive(false);
            SetVisible(detailReadDescBtn, false);
            SetVisible(detailSpoilersBtn, false);
            SetVisible(detailBtn1, false);
            SetVisible(detailBtn2, false);
            SetVisible(detailBtn3, false);

            if (fullDescBodyText != null) fullDescBodyText.gameObject.SetActive(false);

            if (confirmBodyText != null) confirmBodyText.gameObject.SetActive(false);
            SetVisible(confirmVoyageNameBtn, false);
            SetVisible(confirmWorldNameBtn, false);
            SetVisible(confirmYesBtn, false);
            SetVisible(confirmCancelBtn, false);

            if (accountBodyText != null) accountBodyText.gameObject.SetActive(false);
            SetVisible(accountActionBtn, false);
            SetVisible(accountOpenBrowserBtn, false);
        }

        // Construction

        private void PlaceInFrontOfPlayer()
        {
            bool vr = Settings.VRLookEnabled && Refs.observerMirror != null;
            var anchor = vr ? Refs.observerMirror.transform : Camera.main != null ? Camera.main.transform : null;
            holder.transform.SetParent(anchor, false);
            holder.transform.localPosition = vr ? new Vector3(0f, 0f, 1.3f) : new Vector3(0f, -1.1f, 1.3f);
            holder.transform.localRotation = Quaternion.identity;
            holder.transform.localScale = Vector3.one * .5f;
            root.localPosition = new Vector3(0f, vr ? 0f : 2.2f, 2.4f);
            var view = uiCamera != null ? uiCamera : Camera.main;
            float fov = view != null ? view.fieldOfView : 60f, aspect = view != null ? view.aspect : 16f / 9f;
            float visibleHeight = 2f * PageDistance * Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
            float fit = Mathf.Min(PaperScreenHeight * visibleHeight / (PaperHeight * .5f),
                PaperScreenWidth * visibleHeight * aspect / (PaperWidth * .5f));
            root.localScale = Vector3.one * fit;
        }

        private bool EnsureBuilt()
        {
            if (holder != null) return true;
            try { Build(); return true; }
            catch (Exception ex)
            {
                Plugin.LogOnce("Voyage Recorder could not build its parchment board menu: " + ex);
                if (holder != null) Destroy(holder);
                holder = null;
                return false;
            }
        }

        private void Build()
        {
            var menu = FindObjectOfType<StartMenu>();
            var choice = menu != null ? ChoiceUiField?.GetValue(menu) as GameObject : null;
            if (choice == null) throw new InvalidOperationException("Sailwind's menu panel was not found.");
            var templateRoot = choice.transform;
            var confirm = templateRoot.Find("button confirm");
            var title = templateRoot.Find("text title")?.GetComponent<TextMesh>();
            var panel = templateRoot.Find("bg");
            fontTemplate = confirm != null ? confirm.Find("text")?.GetComponent<TextMesh>() : null;
            if (confirm == null || title == null || panel == null || fontTemplate == null)
                throw new InvalidOperationException("Sailwind's menu templates were not found.");
            buttonTemplate = confirm.gameObject;
            titleTemplate = title;
            uiCamera = GameObject.Find("UI camera")?.GetComponent<Camera>();
            flatShader = Shader.Find("Sprites/Default");
            flatFallback = panel.GetComponent<Renderer>()?.sharedMaterial;

            holder = new GameObject("Voyage Recorder parchment menu");
            holder.SetActive(false);
            holder.layer = choice.layer;
            root = new GameObject("page").transform;
            root.gameObject.layer = choice.layer;
            root.SetParent(holder.transform, false);

            var sheet = Instantiate(panel.gameObject, root, false);
            sheet.name = "paper";
            sheet.transform.localPosition = new Vector3(0f, 0f, .06f);
            sheet.transform.localRotation = panel.localRotation;
            var mesh = sheet.GetComponent<MeshFilter>()?.sharedMesh;
            var size = mesh != null ? mesh.bounds.size : Vector3.one;
            sheet.transform.localScale = new Vector3(panel.localScale.x,
                PaperWidth / Mathf.Max(.01f, size.y), PaperHeight / Mathf.Max(.01f, size.z));

            var blocker = new GameObject("pointer blocker");
            blocker.layer = root.gameObject.layer;
            blocker.transform.SetParent(root, false);
            blocker.transform.localPosition = new Vector3(0f, 0f, .06f);
            blocker.AddComponent<BoxCollider>().size = new Vector3(PaperWidth, PaperHeight, .02f);

            titleText = TitleLabel("Chartroom Voyages", 0f, 1.56f, .021f, Ink);
            subtitleText = BodyLabel("", 0f, 1.31f, .0112f, SubInk);
            statusText = BodyLabel("", 0f, -1.44f, .0108f, AccentInk);

            backButton = Button("Back", -2.18f, -1.72f, .62f, .18f, Back);
            cornerGithubBtn = Button("GitHub", -2.18f, -1.72f, .86f, .17f, () => { currentPage = PageKind.Account; statusMessage = ""; Refresh(); });
            refreshButton = Button("Refresh", 1.36f, -1.72f, .74f, .17f, OnRefreshClicked);
            prevButton = Button("<", -.55f, -1.72f, .28f, .18f, () => ChangePage(-1));
            pageText = BodyLabel("", 0f, -1.72f, .0108f, Ink);
            nextButton = Button(">", .55f, -1.72f, .28f, .18f, () => ChangePage(1));
            closeButton = Button("Close", 2.18f, -1.72f, .62f, .18f, Close);

            // Home page
            homeRacesBtn = Button("Races & Leaderboards", 0f, .92f, 2.95f, .27f, () => { currentPage = PageKind.Races; listPageIndex = 0; statusMessage = ""; Refresh(); });
            homeWorldsBtn = Button("Worlds & Voyages", 0f, .54f, 2.95f, .27f, () => { currentPage = PageKind.Worlds; listPageIndex = 0; statusMessage = ""; Refresh(); });
            homeActiveRaceBtn = Button("Active Race", 0f, .16f, 2.95f, .25f, () =>
            {
                if (plugin.ActiveRace.Course != null)
                {
                    selectedBoard = plugin.ActiveRace.Course;
                    pinnedPage = PageKind.CourseDetail;
                    currentPage = PageKind.CourseDetail;
                    UploadAndPinChart(ChartPreview.RenderCourse(selectedBoard, ChartTexW, ChartTexH,
                        plugin.CurrentPlayerGlobe()?.z, plugin.CurrentPlayerGlobe()?.x));
                    Refresh();
                }
            });
            homePublishVoyageBtn = Button("Publish Current Voyage", 0f, -.22f, 2.95f, .27f, PreparePublishVoyage);
            homeWebsiteBtn = Button("Open Chartroom Voyages Website", 0f, -.60f, 2.95f, .25f, () =>
            {
                try { Application.OpenURL(VoyageExport.SiteBaseUrl); } catch { }
            });
            homeInfoText = BodyLabel("", 0f, -1.04f, .0108f, Ink);

            // Paginated list rows (7 per page for both Races and Worlds) with left / middle / right columns
            for (int i = 0; i < WorldsPerPage; i++)
            {
                int slot = i;
                float y = 1.04f - i * .33f;
                listRowButtons[i] = Button("", 0f, y, 4.70f, .24f, () =>
                {
                    if (currentPage == PageKind.Races)
                    {
                        int idx = listPageIndex * RacesPerPage + slot;
                        if (idx >= 0 && idx < allCourses.Count) OpenCourseDetail(allCourses[idx].Id);
                    }
                    else if (currentPage == PageKind.Worlds)
                    {
                        int idx = listPageIndex * WorldsPerPage + slot;
                        if (idx >= 0 && idx < allWorlds.Count) OpenWorldDetail(allWorlds[idx].Key);
                    }
                });
                TextMesh baseText = ButtonText(listRowButtons[i]);
                float textZ = baseText != null ? root.InverseTransformPoint(baseText.transform.position).z : (titleTemplate.transform.localPosition.z - .02f);
                listColLeft[i] = RowColumnLabel(-2.18f, y, textZ, TextAnchor.MiddleLeft, TextAlignment.Left, Ink);
                listColMid[i] = RowColumnLabel(0.25f, y, textZ, TextAnchor.MiddleLeft, TextAlignment.Left, SubInk);
                listColRight[i] = RowColumnLabel(2.18f, y, textZ, TextAnchor.MiddleRight, TextAlignment.Right, SubInk);
            }

            // Detail page: left chart preview quad
            chartQuadGo = new GameObject("chart preview");
            chartQuadGo.layer = root.gameObject.layer;
            chartQuadGo.transform.SetParent(root, false);
            chartQuadGo.transform.localPosition = new Vector3(-1.32f, .26f, .03f);
            chartQuadGo.transform.localScale = new Vector3(2.40f, 1.65f, 1f);
            chartQuadGo.AddComponent<MeshFilter>().sharedMesh = UnitQuad;
            var renderer = chartQuadGo.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            chartMaterial = flatShader != null ? new Material(flatShader) : new Material(flatFallback);
            chartMaterial.mainTexture = Texture2D.whiteTexture;
            ownedMaterials.Add(chartMaterial);
            renderer.sharedMaterial = chartMaterial;

            chartLegendText = BodyLabel("", -1.32f, -.68f, .0088f, Ink);

            // Detail page: right summary, Read Description, title-font Leaderboard header, and top-aligned entries
            detailSummaryText = BodyLabel("", 1.28f, .92f, .0096f, Ink);
            detailReadDescBtn = Button("Read Description", 1.28f, .54f, 1.30f, .16f, () => { currentPage = PageKind.CourseDescription; Refresh(); });
            detailListHeaderText = TitleLabel("— Leaderboard —", 1.28f, .22f, .0135f, Ink);
            detailListBodyText = BodyLabel("", 1.28f, .04f, .0100f, Ink);
            detailListBodyText.anchor = TextAnchor.UpperCenter;
            detailSpoilersBtn = Button("Show Spoilers: Off", -1.32f, -.88f, 1.45f, .16f, OnToggleSpoilers);
            detailHintText = BodyLabel("", 1.28f, -.88f, .0090f, SubInk);

            detailBtn1 = Button("", -1.45f, -1.14f, 1.35f, .22f, () =>
            {
                if (currentPage == PageKind.CourseDetail) OnToggleTrackRace();
                else if (currentPage == PageKind.WorldDetail && selectedWorld != null) OpenWorldDetail(selectedWorld.Key);
            });
            detailBtn2 = Button("", .10f, -1.14f, 1.55f, .22f, () =>
            {
                if (currentPage == PageKind.CourseDetail) PrepareSubmitRaceRun();
            });
            detailBtn3 = Button("Open on Web", 1.65f, -1.14f, 1.25f, .22f, () =>
            {
                if (currentPage == PageKind.CourseDetail && selectedBoard != null)
                    try { Application.OpenURL(VoyageExport.CoursePageUrl(selectedBoard.Id)); } catch { }
                else if (currentPage == PageKind.WorldDetail && selectedWorld != null)
                    try { Application.OpenURL(VoyageExport.WorldPageUrl(selectedWorld.Key)); } catch { }
            });

            // Full course description page
            fullDescBodyText = BodyLabel("", 0f, .10f, .0102f, Ink);

            // Confirm publish page (editable Voyage Name + optional World Name, left-aligned details)
            confirmVoyageNameBtn = Button("Voyage Name: My Voyage", 0f, .92f, 3.80f, .23f, () => { if (!busy) { editingField = EditField.VoyageName; Refresh(); } });
            confirmWorldNameBtn = Button("World Name: ", 0f, .60f, 3.80f, .23f, () => { if (!busy) { editingField = EditField.WorldName; Refresh(); } });
            confirmBodyText = BodyLabel("", -1.85f, -.08f, .0110f, Ink);
            confirmBodyText.anchor = TextAnchor.MiddleLeft;
            confirmBodyText.alignment = TextAlignment.Left;
            confirmYesBtn = Button("Confirm & Upload", -.95f, -.88f, 1.75f, .27f, ExecuteConfirmedPublish);
            confirmCancelBtn = Button("Cancel", .95f, -.88f, 1.40f, .27f, Back);

            // Account page
            accountBodyText = BodyLabel("", 0f, .45f, .0112f, Ink);
            accountActionBtn = Button("Sign In with GitHub", 0f, -.32f, 2.20f, .28f, OnAccountAction);
            accountOpenBrowserBtn = Button("Open github.com/login/device", 0f, -.74f, 2.40f, .24f, () =>
            {
                if (!string.IsNullOrEmpty(pendingVerifyUrl))
                    try { Application.OpenURL(pendingVerifyUrl); } catch { }
            });
        }

        private TextMesh TitleLabel(string value, float x, float y, float scale, Color color)
        {
            var label = Instantiate(titleTemplate.gameObject, root, false);
            label.name = "title label";
            label.transform.localPosition = new Vector3(x, y, titleTemplate.transform.localPosition.z);
            label.transform.localRotation = titleTemplate.transform.localRotation;
            label.transform.localScale = Vector3.one * scale;
            var text = label.GetComponent<TextMesh>();
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = color;
            text.text = value;
            return text;
        }

        private TextMesh RowColumnLabel(float x, float y, float z, TextAnchor anchor, TextAlignment align, Color color)
        {
            var label = Instantiate(titleTemplate.gameObject, root, false);
            label.name = "row col";
            label.transform.localPosition = new Vector3(x, y, z);
            label.transform.localRotation = titleTemplate.transform.localRotation;
            label.transform.localScale = Vector3.one * .0122f;
            var text = label.GetComponent<TextMesh>();
            text.font = fontTemplate.font;
            text.fontStyle = FontStyle.Bold;
            text.fontSize = fontTemplate.fontSize;
            text.characterSize = fontTemplate.characterSize;
            text.GetComponent<Renderer>().sharedMaterial = fontTemplate.GetComponent<Renderer>().sharedMaterial;
            text.anchor = anchor;
            text.alignment = align;
            text.color = color;
            text.text = "";
            return text;
        }

        private void SetRowColumns(int i, string left, string mid, Color midColor, string right)
        {
            if (listColLeft[i] != null) { listColLeft[i].gameObject.SetActive(true); listColLeft[i].text = left ?? ""; listColLeft[i].color = Ink; }
            if (listColMid[i] != null) { listColMid[i].gameObject.SetActive(!string.IsNullOrEmpty(mid)); listColMid[i].text = mid ?? ""; listColMid[i].color = midColor; }
            if (listColRight[i] != null) { listColRight[i].gameObject.SetActive(true); listColRight[i].text = right ?? ""; listColRight[i].color = SubInk; }
        }

        private TextMesh BodyLabel(string value, float x, float y, float scale, Color color)
        {
            var label = Instantiate(titleTemplate.gameObject, root, false);
            label.name = "label";
            label.transform.localPosition = new Vector3(x, y, titleTemplate.transform.localPosition.z);
            label.transform.localRotation = titleTemplate.transform.localRotation;
            label.transform.localScale = Vector3.one * scale;
            var text = label.GetComponent<TextMesh>();
            text.font = fontTemplate.font;
            text.fontStyle = FontStyle.Bold;
            text.fontSize = fontTemplate.fontSize;
            text.characterSize = fontTemplate.characterSize;
            text.GetComponent<Renderer>().sharedMaterial = fontTemplate.GetComponent<Renderer>().sharedMaterial;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = color;
            text.text = value;
            return text;
        }

        private BoardButton Button(string label, float x, float y, float width, float height, Action onClick)
        {
            var visual = Instantiate(buttonTemplate, root, false);
            visual.name = "button " + label;
            visual.transform.localPosition = new Vector3(x, y, buttonTemplate.transform.localPosition.z);
            visual.transform.localRotation = buttonTemplate.transform.localRotation;
            visual.transform.localScale = Vector3.one;
            var native = visual.GetComponentInChildren<StartMenuButton>(true);
            if (native == null) throw new InvalidOperationException("Cloned menu button has no pointer target.");
            var surface = native.transform;
            DestroyImmediate(native);
            var mesh = surface.GetComponent<MeshFilter>()?.sharedMesh;
            var meshSize = mesh != null ? mesh.bounds.size : Vector3.one;
            surface.localScale = new Vector3(width / Mathf.Max(.01f, meshSize.x), height / Mathf.Max(.01f, meshSize.y), surface.localScale.z);
            var texts = visual.GetComponentsInChildren<TextMesh>(true);
            for (int i = 1; i < texts.Length; i++) texts[i].gameObject.SetActive(false);
            foreach (var collider in visual.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            var button = surface.gameObject.AddComponent<BoardButton>();
            button.Area = () => new Rect(x - width / 2f, y - height / 2f, width, height);
            targets.Add(button);
            button.Clicked = onClick;
            button.lookText = "";
            button.description = "";
            buttonWidths[button] = width;
            SetText(button, label, Ink);
            return button;
        }

        private static TextMesh ButtonText(BoardButton button) =>
            button != null ? button.transform.parent.GetComponentInChildren<TextMesh>(true) : null;

        private void SetText(BoardButton button, string value, Color color)
        {
            var text = ButtonText(button);
            if (text == null) return;
            text.text = value;
            text.color = color;
            int longest = 1;
            foreach (string line in value.Split('\n')) longest = Math.Max(longest, line.Length);
            buttonWidths.TryGetValue(button, out float width);
            text.transform.localScale = Vector3.one * Mathf.Min(MaxButtonText, width * .88f / (3.45f * longest));
        }

        private static void SetVisible(BoardButton button, bool visible)
        {
            if (button != null) button.transform.parent.gameObject.SetActive(visible);
        }

        private static string Trim(string value, int max) =>
            string.IsNullOrEmpty(value) ? "" : (value.Length <= max ? value : value.Substring(0, max - 3) + "...");

        private static string Wrap(string value, int width, int maxLines)
        {
            var result = new List<string>();
            string rest = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            while (rest.Length > 0 && result.Count < maxLines)
            {
                if (rest.Length <= width) { result.Add(rest); rest = ""; break; }
                int cut = rest.LastIndexOf(' ', width);
                if (cut <= 0) cut = width;
                result.Add(rest.Substring(0, cut).TrimEnd());
                rest = rest.Substring(cut).TrimStart();
            }
            if (rest.Length > 0 && result.Count > 0) result[result.Count - 1] = Trim(result[result.Count - 1] + " " + rest, width);
            return string.Join("\n", result.ToArray());
        }

        private static string WrapParagraphs(string value, int width, int maxLines)
        {
            var result = new List<string>();
            string[] paragraphs = (value ?? "").Replace("\r", "").Split('\n');
            foreach (string para in paragraphs)
            {
                if (result.Count >= maxLines) break;
                string rest = para.Trim();
                if (rest.Length == 0)
                {
                    if (result.Count > 0 && result[result.Count - 1].Length > 0) result.Add("");
                    continue;
                }
                while (rest.Length > 0 && result.Count < maxLines)
                {
                    if (rest.Length <= width) { result.Add(rest); rest = ""; break; }
                    int cut = rest.LastIndexOf(' ', width);
                    if (cut <= 0) cut = width;
                    result.Add(rest.Substring(0, cut).TrimEnd());
                    rest = rest.Substring(cut).TrimStart();
                }
            }
            return string.Join("\n", result.ToArray());
        }

        private void OnApplicationQuit()
        {
            CancelLogin();
            StopAllCoroutines();
            plugin?.SiteClient?.AbortPending();
        }

        private void OnDestroy()
        {
            CancelLogin();
            StopAllCoroutines();
            plugin?.SiteClient?.AbortPending();
            if (chartTexture != null) Destroy(chartTexture);
            foreach (var material in ownedMaterials) if (material != null) Destroy(material);
            if (holder != null) Destroy(holder);
        }
    }
}
