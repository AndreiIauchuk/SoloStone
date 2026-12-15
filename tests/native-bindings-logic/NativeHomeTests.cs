global using SceneMgr = NativeMatchmakingBoundary.SceneMgr;

// Test only the adapter's effects; pinned native signatures are checked in Program.cs.
internal static class NativeHomeTests
{
    private static void NativeHiddenCall(Box box) => NativeHomeUI.ApplyModePolicy(box, null);

    internal static void Run()
    {
        var box = new Box();
        foreach (var button in new[] { box.m_BattleGroundsButton })
        {
            button.gameObject.SetActive(false);
            NativeHomeUI.DisableMode(box, button);
            Check(button.gameObject.activeSelf && button.DisabledVisual, "unsupported mode face must be visible and grey");
            Check(!button.IsEnabled(UIEventType.PRESS) && !button.IsEnabled(UIEventType.RELEASE), "unsupported mode must reject clicks");
            Check(button.IsEnabled(UIEventType.ROLLOVER) && button.IsEnabled(UIEventType.ROLLOUT), "disabled modes must keep hover");
            Check(!NativeHomeUI.ShowModeTooltip(box, button), "replace retail tooltip");
            Check(button.Tooltip.Body == "Not done yet! In the backlog", "show backlog tooltip");
            Check(!NativeHomeUI.HideModeTooltip(box, button) && !button.Tooltip.Visible, "hide tooltip on exit");
        }
        Check(NativeHomeUI.ShowModeTooltip(box, box.m_ArenaButton), "playable Arena keeps native hover");
        var campaignLogs = new List<string>();
        NativeHomeUI.ApplyModePolicy(box, campaignLogs.Add);
        Check(box.m_BattleGroundsButton.GetText() == "Fan-made modes", "disabled Battlegrounds face must read Fan-made modes");
        Check(box.m_ArenaButton.GetText() == "Native mode", "Arena face keeps its native label");
        box.m_BattleGroundsButton.SetText("Battlegrounds"); // Box.SetupButtonText on HUB load
        NativeHomeUI.BeginHub();
        NativeHomeUI.UpdateJournal(box, campaignLogs.Add);
        Check(box.m_BattleGroundsButton.GetText() == "Fan-made modes" && campaignLogs.Any(l => l.Contains("battlegrounds label -> Fan-made modes")),
            "periodic enforcement restores Fan-made modes after a native text reset");
        // One switch: an entry that stops applying (implemented mode) is neither relabelled nor swapped.
        var gated = new Box();
        var campaignSlot = new UnityEngine.Vector3(0, -2, 0);
        var arenaSlotPos = new UnityEngine.Vector3(0, -4, 0);
        gated.m_BattleGroundsButton.transform.localPosition = campaignSlot;
        gated.m_ArenaButton.transform.localPosition = arenaSlotPos;
        gated.m_BattleGroundsButton.SetText("Battlegrounds");
        NativeHomeUI.ApplyModePolicy(gated, null, id => false);
        Check(gated.m_BattleGroundsButton.GetText() == "Battlegrounds" && gated.m_ArenaButton.transform.localPosition == arenaSlotPos,
            "no entry policy: no relabel and no swap");
        NativeHomeUI.ApplyModePolicy(gated, null, id => id == "home.battlegrounds");
        Check(gated.m_BattleGroundsButton.GetText() == "Fan-made modes" && gated.m_ArenaButton.transform.localPosition == campaignSlot,
            "Arena enabled: Fan-made modes relabelled and Arena stays above it");
        var arenaOnly = new Box();
        arenaOnly.m_BattleGroundsButton.transform.localPosition = campaignSlot;
        arenaOnly.m_ArenaButton.transform.localPosition = arenaSlotPos;
        arenaOnly.m_BattleGroundsButton.SetText("Battlegrounds");
        NativeHomeUI.ApplyModePolicy(arenaOnly, null, id => id == "home.arena");
        Check(arenaOnly.m_ArenaButton.transform.localPosition == arenaSlotPos && arenaOnly.m_BattleGroundsButton.transform.localPosition == campaignSlot
            && arenaOnly.m_BattleGroundsButton.GetText() == "Battlegrounds", "Fan-made modes entry inactive: slots and label untouched");
        NativeHomeUI.ApplyModePolicy(gated, null, id => true);
        Check(gated.m_ArenaButton.transform.localPosition == campaignSlot, "both entries active: swap");

        // Owner order Hearthstone / Arena / Fan-made modes: swap the two buttons' slots, keep identity, survive re-layout.
        UnityEngine.Mesh MeshOf(string name) => new UnityEngine.Mesh { name = name };
        var slotBoxA = new Box();
        slotBoxA.m_BattleGroundsButton.transform.localPosition = campaignSlot;
        slotBoxA.m_ArenaButton.transform.localPosition = arenaSlotPos;
        var slotLogs = new List<string>();
        // Plates that are not ready yet: the slots swap, the meshes wait and the retry is announced once.
        NativeHomeUI.ApplyModePolicy(slotBoxA, slotLogs.Add);
        NativeHomeUI.ApplyModePolicy(slotBoxA, slotLogs.Add);
        Check(slotBoxA.m_ArenaButton.transform.localPosition == campaignSlot && slotBoxA.m_BattleGroundsButton.transform.localPosition == arenaSlotPos,
            "Arena takes the upper slot and Fan-made modes the lower one");
        Check(slotLogs.Count(l => l.Contains("slots swapped")) == 1, "log the swap once per Box");
        Check(slotLogs.Count(l => l.Contains("not ready")) == 1 && !slotLogs.Any(l => l.Contains("traded")), "missing mesh filters: wait, no trade");
        var arenaMeshFilter = new UnityEngine.MeshFilter { sharedMesh = MeshOf("plate-third") };
        var campaignMeshFilter = new UnityEngine.MeshFilter { sharedMesh = MeshOf("plate-second") };
        slotBoxA.m_ArenaButton.m_ButtonMeshRenderer = new UnityEngine.Renderer { Extra = arenaMeshFilter };
        slotBoxA.m_BattleGroundsButton.m_ButtonMeshRenderer = new UnityEngine.Renderer { Extra = null }; // one filter still missing
        NativeHomeUI.ApplyModePolicy(slotBoxA, slotLogs.Add);
        Check(arenaMeshFilter.sharedMesh.name == "plate-third", "one missing filter: still no trade");
        slotBoxA.m_BattleGroundsButton.m_ButtonMeshRenderer = new UnityEngine.Renderer { Extra = campaignMeshFilter };
        NativeHomeUI.ApplyModePolicy(slotBoxA, slotLogs.Add);
        Check(arenaMeshFilter.sharedMesh.name == "plate-second" && campaignMeshFilter.sharedMesh.name == "plate-third",
            "plates trade meshes once both exist, so each fits the socket it now sits in");
        NativeHomeUI.ApplyModePolicy(slotBoxA, slotLogs.Add);
        Check(arenaMeshFilter.sharedMesh.name == "plate-second" && slotLogs.Count(l => l.Contains("traded")) == 1,
            "meshes are traded once, not flipped back by repeat calls");
        slotBoxA.m_BattleGroundsButton.transform.localPosition = campaignSlot; // native re-layout restores authored slots
        slotBoxA.m_ArenaButton.transform.localPosition = arenaSlotPos;
        NativeHiddenCall(slotBoxA);
        Check(slotBoxA.m_ArenaButton.transform.localPosition == campaignSlot && slotBoxA.m_BattleGroundsButton.transform.localPosition == arenaSlotPos,
            "swap survives native re-layout");
        Check(arenaMeshFilter.sharedMesh.name == "plate-second", "re-layout does not re-trade meshes");
        slotBoxA.m_BattleGroundsButton.transform.localPosition = campaignSlot;
        slotBoxA.m_ArenaButton.transform.localPosition = arenaSlotPos;
        NativeHomeUI.BeginHub();
        UnityEngine.Time.realtimeSinceStartup = 1000;
        NativeHomeUI.UpdateJournal(slotBoxA, slotLogs.Add);
        Check(slotBoxA.m_ArenaButton.transform.localPosition == campaignSlot, "swap survives native re-layout via the periodic scan");
        Check(slotBoxA.m_BattleGroundsButton.GetText() == "Fan-made modes" && slotBoxA.m_ArenaButton.GetText() == "Native mode",
            "labels stay with their own buttons after the swap");
        // A-B-A: another Box in between must not disturb A's state (no second mesh trade, no position flip).
        var slotBoxB = new Box(); // a reloaded HUB builds a new Box with the authored slots
        slotBoxB.m_BattleGroundsButton.transform.localPosition = campaignSlot;
        slotBoxB.m_ArenaButton.transform.localPosition = arenaSlotPos;
        var bArena = new UnityEngine.MeshFilter { sharedMesh = MeshOf("b-third") };
        var bCampaign = new UnityEngine.MeshFilter { sharedMesh = MeshOf("b-second") };
        slotBoxB.m_ArenaButton.m_ButtonMeshRenderer = new UnityEngine.Renderer { Extra = bArena };
        slotBoxB.m_BattleGroundsButton.m_ButtonMeshRenderer = new UnityEngine.Renderer { Extra = bCampaign };
        NativeHomeUI.ApplyModePolicy(slotBoxB, null);
        Check(slotBoxB.m_ArenaButton.transform.localPosition == campaignSlot && bArena.sharedMesh.name == "b-second",
            "a reloaded Box is swapped from its own current slots");
        NativeHomeUI.ApplyModePolicy(slotBoxA, null);
        NativeHomeUI.ApplyModePolicy(slotBoxB, null);
        NativeHomeUI.ApplyModePolicy(slotBoxA, null);
        Check(slotBoxA.m_ArenaButton.transform.localPosition == campaignSlot && slotBoxA.m_BattleGroundsButton.transform.localPosition == arenaSlotPos
            && arenaMeshFilter.sharedMesh.name == "plate-second" && bArena.sharedMesh.name == "b-second" && bCampaign.sharedMesh.name == "b-third",
            "A-B-A alternation keeps each Box's swap and mesh trade exactly once");
        UnityEngine.Time.realtimeSinceStartup = 0;
        Check(!box.m_PlayButton.DisabledVisual && box.m_PlayButton.IsEnabled(UIEventType.RELEASE), "Play must remain usable");
        Check(NativeHomeUI.ShowModeTooltip(box, box.m_PlayButton), "retain native Play tooltip");
        box.m_EmptyFourthButton.SetActive(true);
        box.m_GameModesButton.gameObject.SetActive(false);
        NativeHomeUI.DisableMode(box, box.m_GameModesButton);
        Check(!box.m_GameModesButton.gameObject.activeSelf && box.m_EmptyFourthButton.activeSelf, "keep native decorative plate");
        // After a match Box.ShowGameModesButton shows the Modes face and hides the plate: restore the boot look.
        box.m_EmptyFourthButton.SetActive(false);
        box.m_GameModesButton.gameObject.SetActive(true);
        NativeHomeUI.DisableMode(box, box.m_GameModesButton);
        Check(!box.m_GameModesButton.gameObject.activeSelf && box.m_EmptyFourthButton.activeSelf,
            "post-match fourth slot matches boot: decorative plate, no Modes face");
        var plate = box.m_EmptyFourthButton;
        box.m_EmptyFourthButton = null;
        box.m_GameModesButton.gameObject.SetActive(false);
        NativeHomeUI.DisableMode(box, box.m_GameModesButton);
        Check(box.m_GameModesButton.gameObject.activeSelf && box.m_GameModesButton.DisabledVisual, "layout without a plate keeps a disabled Modes face");
        box.m_EmptyFourthButton = plate;

        var journalLabel = new UberText { Text = "GLUE_JOURNAL" };
        journalLabel.transform.name = "JournalText";
        journalLabel.transform.parent.name = "DrawerLabels";
        var storeLabel = new UberText { Text = "Store" };
        var closedStoreLabel = new UberText { Text = "GLUE_JOURNAL" };
        box.m_StoreButton.m_storeClosedText = closedStoreLabel;
        var packsLabel = new UberText { Text = "Open Packs" };
        var collectionLabel = new UberText { Text = "My Collection" };
        box.Texts = new[] { journalLabel, storeLabel, closedStoreLabel, packsLabel, collectionLabel };
        box.m_StoreButton.m_storeText = storeLabel;
        var hiddenLabels = new List<string>();
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!journalLabel.gameObject.activeSelf, "hide detached Journal localisation label");
        Check(storeLabel.gameObject.activeSelf && packsLabel.gameObject.activeSelf && collectionLabel.gameObject.activeSelf,
            "keep Store, Packs and Collection labels visible");
        journalLabel.gameObject.SetActive(true); // native refresh
        journalLabel.Text = "Journal"; // localisation resolves key
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!journalLabel.gameObject.activeSelf, "hide Journal again after refresh and localisation");
        Check(hiddenLabels.Count(l => l.StartsWith("NATIVE_MENU journal label hidden ")) == 1
            && hiddenLabels.Any(l => l.Contains("DrawerLabels/JournalText")), "log hidden label path once");
        // Store label remains protected even if a native binding temporarily supplies Journal text.
        storeLabel.Text = "GLUE_JOURNAL";
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(storeLabel.gameObject.activeSelf && closedStoreLabel.gameObject.activeSelf, "never hide Store text meshes");
        var blankLabel = new UberText { Text = "" };
        box.Texts = new[] { journalLabel, blankLabel };
        GameStrings.JournalText = ""; // missing localisation key
        journalLabel.gameObject.SetActive(true);
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!journalLabel.gameObject.activeSelf && blankLabel.gameObject.activeSelf, "missing key must not hide unrelated blank labels");
        GameStrings.JournalText = "[xx] Journal";
        journalLabel.Text = "[xx] Journal";
        journalLabel.gameObject.SetActive(true);
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!journalLabel.gameObject.activeSelf, "hide localised Journal label");
        GameStrings.JournalText = "Journal";
        box.Texts = Array.Empty<UberText>();
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);

        // Journal templates can live outside Box and have late-bound non-Uber text.
        var spawned = new Hearthstone.UI.Widget();
        spawned.transform.name = "JournalTemplate";
        var widget = new Hearthstone.UI.WidgetInstance { Widget = spawned };
        widget.transform.name = "JournalWidget";
        box.m_journalButtonWidget = widget;
        var slotLabel = new TMPro.TMP_Text { text = "Unresolved binding" };
        slotLabel.transform.name = "ButtonName";
        widget.transform.parent.Children.Add(slotLabel.transform);
        slotLabel.transform.parent = widget.transform.parent;
        var lateText = new UnityEngine.TextMesh { text = "GLOBAL_JOURNAL" };
        lateText.transform.name = "LateLabel";
        var keepPacks = new TMPro.TMP_Text { text = "Open Packs" };
        box.Components = new UnityEngine.Component[] { lateText, keepPacks };
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(widget.Hidden && spawned.Hidden && !spawned.gameObject.activeSelf, "hide independent widget template through native Hide and its root");
        Check(!slotLabel.gameObject.activeSelf, "hide widget sibling label regardless of component type or binding value");
        Check(!lateText.gameObject.activeSelf && keepPacks.gameObject.activeSelf, "hide TextMesh Journal alias while keeping packs");
        spawned.gameObject.SetActive(true);
        lateText.gameObject.SetActive(true);
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!spawned.gameObject.activeSelf && !lateText.gameObject.activeSelf, "native refresh must not restore Journal template or label");
        var tmpLabel = new TMPro.TMP_Text { text = "GLUE_QUEST_LOG" };
        box.Components = new UnityEngine.Component[] { tmpLabel, keepPacks };
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(!tmpLabel.gameObject.activeSelf && keepPacks.gameObject.activeSelf, "hide TMP Journal alias");
        // A Journal-named parent can still be a shared bar. Protect retained controls and their label.
        var shared = widget.transform.parent;
        shared.name = "JournalHubButtons";
        box.m_StoreButton.transform.parent = shared;
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(shared.gameObject.activeSelf, "do not hide a Journal-named shared drawer");
        slotLabel.gameObject.SetActive(true);
        NativeHomeUI.HideJournalLabels(box, hiddenLabels.Add);
        Check(slotLabel.gameObject.activeSelf, "protect ButtonName when shared with Store");
        box.m_StoreButton.transform.parent = new UnityEngine.Transform();
        var logs = new List<string>();
        var diagnosticsBox = new Box();
        diagnosticsBox.Components = Enumerable.Range(0, 45).Select(i => {
            var text = new TMPro.TMP_Text { text = "Drawer " + i + "\nsecond line" };
            text.transform.name = "Label" + i;
            return (UnityEngine.Component)text;
        }).ToArray();
        NativeHomeUI.BeginHub();
        UnityEngine.Time.realtimeSinceStartup = 3;
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        Check(!logs.Any(l => l.StartsWith("NATIVE_MENU text ")), "no per-label text dump");
        Check(logs.Count(l => l.Contains("journal labels=0") && l.Contains("activeTexts=45")) == 1, "log a Journal miss explicitly in one summary line");
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        UnityEngine.Time.realtimeSinceStartup = 6;
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        Check(logs.Count(l => l.Contains("NATIVE_MENU journal labels=")) == 1, "summarise only once per HUB load");
        NativeHomeUI.BeginHub();
        UnityEngine.Time.realtimeSinceStartup = 9;
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        Check(logs.Count(l => l.Contains("NATIVE_MENU journal labels=")) == 2, "summarise again on next HUB load even with same Box");
        var lateBound = new TMPro.TMP_Text { text = "" };
        diagnosticsBox.Components = new UnityEngine.Component[] { lateBound };
        UnityEngine.Time.realtimeSinceStartup = 10;
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        Check(lateBound.gameObject.activeSelf, "keep unresolved unrelated text");
        lateBound.text = "Journal";
        UnityEngine.Time.realtimeSinceStartup = 11;
        NativeHomeUI.UpdateJournal(diagnosticsBox, logs.Add);
        Check(!lateBound.gameObject.activeSelf, "catch localization after initial HUB dump");
        box.Components = Array.Empty<UnityEngine.Component>();

        var store = box.m_StoreButton.transform.parent;
        var packs = box.m_OpenPacksButton.transform.parent;
        var collection = box.m_CollectionButton.transform.parent;
        store.position = new UnityEngine.Vector3(-20, 2, 3);
        packs.position = new UnityEngine.Vector3(4, 2, 3);
        collection.position = new UnityEngine.Vector3(8, 2, 3);
        NativeHomeUI.RefreshDrawer(box, 7);
        Check(store.position.x == 0 && store.position.y == 2 && store.position.z == 3, "move whole Store group to adjacent native spacing");
        Check(packs.position.x == 4 && collection.position.x == 8, "keep native Packs and Collection anchors");
        Check(box.m_OpenPacksButton.Count == 7 && box.m_OpenPacksButton.BadgeVisible, "show unopened pack total");
        NativeHomeUI.RefreshDrawer(box, 8); // purchase
        Check(box.m_OpenPacksButton.Count == 8 && store.position.x == 0, "refresh after purchase without layout drift");
        NativeHomeUI.RefreshDrawer(box, 0); // last pack opened
        Check(box.m_OpenPacksButton.Count == 0 && !box.m_OpenPacksButton.BadgeVisible, "clear badge after last pack");
        var centred = new List<string>();
        box.m_Drawer = new BoxDrawer { Mesh = new UnityEngine.Renderer {
            bounds = new UnityEngine.Bounds { center = new UnityEngine.Vector3(-6, 0, 0), size = new UnityEngine.Vector3(30, 1, 1) } } };
        NativeHomeUI.RefreshDrawer(box, 4, centred.Add);
        Check(store.position.x == -10 && packs.position.x == -6 && collection.position.x == -2 && store.position.y == 2,
            "centre the trio on the drawer mesh with native spacing");
        Check(centred.Count(l => l.StartsWith("NATIVE_MENU drawer centred")) == 1, "log the centring once");
        UnityEngine.Time.realtimeSinceStartup = 20;
        NativeHomeUI.UpdateJournal(box, centred.Add);
        NativeHomeUI.RefreshDrawer(box, 4, centred.Add);
        Check(centred.Count(l => l.StartsWith("NATIVE_MENU drawer centred")) == 1 && packs.position.x == -6 && store.position.x == -10, "re-centring is idempotent");
        store.position = new UnityEngine.Vector3(-20, 2, 3); // native re-layout restores prefab slots
        packs.position = new UnityEngine.Vector3(4, 2, 3);
        collection.position = new UnityEngine.Vector3(8, 2, 3);
        UnityEngine.Time.realtimeSinceStartup = 21;
        NativeHomeUI.UpdateJournal(box, centred.Add);
        Check(store.position.x == -10 && packs.position.x == -6 && collection.position.x == -2, "re-apply after native re-layout");
        box.m_Drawer.Mesh.bounds = new UnityEngine.Bounds(); // inactive drawer reports empty bounds
        packs.position = new UnityEngine.Vector3(4, 2, 3);
        collection.position = new UnityEngine.Vector3(8, 2, 3);
        NativeHomeUI.RefreshDrawer(box, 4);
        Check(store.position.x == 0 && packs.position.x == 4, "keep adjacent layout without drawer bounds");
        // Some native variants share a drawer parent; never move the whole drawer.
        box.m_StoreButton.transform.parent = packs;
        NativeHomeUI.RefreshDrawer(box, 3);
        Check(packs.position.x == 4, "do not move shared drawer parent");
        // Feats: the drawer Journal slot stays visible, says "Feats" and joins the row at native spacing.
        NativeAchievements.HomeJournalReady = true;
        var feats = new Box();
        var featsLabel = new UberText { Text = "Journal" };
        var featsStore = new UberText { Text = "Store" };
        feats.Texts = new[] { featsLabel, featsStore };
        feats.m_StoreButton.m_storeText = featsStore;
        var featsTemplate = new Hearthstone.UI.WidgetTemplate { IsDesiredHidden = true };
        var featsWidget = new Hearthstone.UI.WidgetInstance { Widget = featsTemplate };
        feats.m_journalButtonWidget = featsWidget;
        // Retail parks the widget under a parent with its own world scale (not 1); the old placement rendered the icon
        // at FeatsScaleFor x that scale, so the slot-parented icon must reproduce it.
        var parkedScale = new UnityEngine.Vector3(3, 3, 3);
        featsWidget.transform.parent.lossyScale = parkedScale;
        // Live hierarchy: BoxButtonParent/{Box_Button_Store, Box_Button_Journal/<widget nest>, ...}.
        var drawerParent = new UnityEngine.Transform();
        var journalSlot = new UnityEngine.Transform { name = "Box_Button_Journal", parent = drawerParent };
        drawerParent.Children.Add(journalSlot);
        foreach (var slot in new[] { feats.m_StoreButton.transform.parent, feats.m_OpenPacksButton.transform.parent, feats.m_CollectionButton.transform.parent })
            slot.parent = drawerParent;
        SceneMgr.Get().FirePreLoad(SceneMgr.Mode.TOURNAMENT);
        try
        {
            NativeHomeUI.HideJournalLabels(feats, null);
            Check(featsTemplate.IsDesiredHidden && !featsWidget.Events.Contains("ENABLE_INTERACTION"),
                "refreshing the Journal label off Hub leaves its widget hidden");
        }
        finally { SceneMgr.Get().FirePreLoad(SceneMgr.Mode.HUB); }
        NativeHomeUI.HideJournalLabels(feats, null);
        Check(featsLabel.gameObject.activeSelf && featsLabel.Text == "Feats" && featsStore.Text == "Store" && !featsWidget.Hidden,
            "healthy Feats keeps the Journal slot visible and labels it Feats");
        try
        {
            GameStrings.Translations["GLUE_PROGRESSION_ACHIEVEMENTS_TITLE"] = "[xx] Feats";
            featsLabel.Text = "Journal";
            NativeHomeUI.HideJournalLabels(feats, null);
            Check(featsLabel.Text == "[xx] Feats", "Journal label uses localized Feats when strings become ready");
        }
        finally { GameStrings.Translations.Clear(); }
        Check(!featsTemplate.IsDesiredHidden && featsWidget.Events.Contains("ENABLE_INTERACTION"),
            "a natively hidden Journal widget is shown and enabled while the drawer is up");
        var fStore = feats.m_StoreButton.transform.parent; var fJournal = journalSlot;
        var fPacks = feats.m_OpenPacksButton.transform.parent; var fCollection = feats.m_CollectionButton.transform.parent;
        fStore.position = new UnityEngine.Vector3(-20, 2, 3); fJournal.position = new UnityEngine.Vector3(-30, 2, 3);
        fPacks.position = new UnityEngine.Vector3(4, 2, 3); fCollection.position = new UnityEngine.Vector3(8, 2, 3);
        feats.m_Drawer = new BoxDrawer { Mesh = new UnityEngine.Renderer {
            bounds = new UnityEngine.Bounds { center = new UnityEngine.Vector3(-6, 0, 0), size = new UnityEngine.Vector3(30, 1, 1) } } };
        var iconOffset = new UnityEngine.Vector3(0.5f, 0.25f, 0);
        feats.m_StoreButton.transform.localPosition = iconOffset;
        NativeHomeUI.RefreshDrawer(feats, 0);
        Check(fStore.position.x == -12 && fJournal.position.x == -8 && fPacks.position.x == -4 && fCollection.position.x == 0
            && fJournal.position.y == 2, "four drawer slots (Store, Feats, Packs, Collection) centre at native spacing");
        // The widget rides the native Journal slot: parented once, placed by local offset only.
        bool Placed() => featsWidget.transform.parent == fJournal && featsWidget.transform.localPosition == iconOffset;
        Check(Placed() && featsWidget.transform.localScale == UnityEngine.Vector3.one * 3.75f,
            "PC/Tablet parents the Journal widget under its slot at the Store icon's local offset, sized 1.25 x the original parent's scale (3)");
        Check(featsWidget.transform.SetParentCalls == 1 && fJournal.Children.Count(c => c == featsWidget.transform) == 1,
            "the Journal widget is re-parented once");
        var sentinel = new UnityEngine.Vector3(99, 98, 97);
        featsWidget.transform.position = sentinel;
        fJournal.position += new UnityEngine.Vector3(0, -0.5f, 0); // native animation moves the slot
        NativeHomeUI.RefreshDrawer(feats, 0);
        NativeHomeUI.SyncJournalPosition(feats);
        Check(featsWidget.transform.position == sentinel && featsWidget.transform.SetParentCalls == 1 && Placed(),
            "placement never writes the world position and does not re-parent again");
        // Drift in the local scale is corrected back to the size derived from the recorded parent scale.
        featsWidget.transform.localScale = UnityEngine.Vector3.one;
        NativeHomeUI.SyncJournalPosition(feats);
        Check(featsWidget.transform.localScale == UnityEngine.Vector3.one * 3.75f, "a drifted local scale is restored to the recorded size");
        fJournal.position -= new UnityEngine.Vector3(0, -0.5f, 0);
        // Retail re-parents the widget (its parking spot): the next placement takes it back, re-reading that parent's scale.
        var parking = new UnityEngine.Transform { lossyScale = parkedScale };
        featsWidget.transform.SetParent(parking, true);
        featsWidget.transform.localPosition = UnityEngine.Vector3.zero;
        NativeHomeUI.SyncJournalPosition(feats);
        Check(Placed() && parking.Children.Count == 0, "a widget re-parented by retail is taken back to the slot");
        // A parent parked at scale 0 is not recorded: the icon keeps a neutral factor (not ~1e-4, not zero) ...
        var zeroParking = new UnityEngine.Transform { lossyScale = UnityEngine.Vector3.zero };
        featsWidget.transform.SetParent(zeroParking, true);
        NativeHomeUI.SyncJournalPosition(feats);
        var zeroScale = featsWidget.transform.localScale;
        Check(Placed() && zeroScale == UnityEngine.Vector3.one * 1.25f && zeroScale.x > 1e-3f,
            "an unusable (zero) original parent scale is not recorded; the icon keeps a visible neutral size");
        // ... and a later retail re-parent with a valid scale is recorded and used.
        featsWidget.transform.SetParent(parking, true);
        NativeHomeUI.SyncJournalPosition(feats);
        Check(Placed() && featsWidget.transform.localScale == UnityEngine.Vector3.one * 3.75f,
            "a valid parent scale seen on a later re-parent is recorded and used");
        // A slot with its own scale keeps the icon's world size (1.25 x 3 over the slot's 2).
        fJournal.lossyScale = new UnityEngine.Vector3(2, 2, 2);
        NativeHomeUI.SyncJournalPosition(feats);
        Check(featsWidget.transform.localScale == UnityEngine.Vector3.one * 1.875f,
            "slot scale is divided out of the icon's world size (original parent scale x icon scale)");
        // A zero or negative slot scale is clamped instead of dividing by zero or flipping the icon.
        fJournal.lossyScale = new UnityEngine.Vector3(0, -1, 0);
        NativeHomeUI.SyncJournalPosition(feats);
        var clamped = featsWidget.transform.localScale;
        float clampedExpected = 1.25f * 3f / 1e-4f;
        Check(clamped.x == clampedExpected && clamped.y == clampedExpected && clamped.z == clampedExpected,
            "a zero or negative slot scale is clamped when dividing it out");
        fJournal.lossyScale = UnityEngine.Vector3.one;
        NativeHomeUI.SyncJournalPosition(feats);
        NativeHomeUI.RefreshDrawer(feats, 0);
        Check(fStore.position.x == -12 && fJournal.position.x == -8, "four-slot centring is idempotent");
        UniversalInputManager.UsePhoneUI = true;
        try
        {
            NativeHomeUI.RefreshDrawer(feats, 0);
            Check(featsWidget.transform.localScale == UnityEngine.Vector3.one * (0.7f * 3f),
                "Phone drawer refresh applies Feats icon scale 0.7 x the original parent's scale");
        }
        finally { UniversalInputManager.UsePhoneUI = false; }
        // Rotation: re-parenting keeps the LOCAL rotation, so it is re-derived once to keep the world rotation the
        // icon had under its old parent (a slot rotated 180 degrees must not turn the icon upside down).
        var rotParking = new UnityEngine.Transform { lossyScale = parkedScale };
        foreach (float slotAngle in new[] { 180f, 37f })
        {
            fJournal.localRotation = UnityEngine.Quaternion.AngleAxisZ(slotAngle);
            featsWidget.transform.SetParent(rotParking, true);
            featsWidget.transform.rotation = UnityEngine.Quaternion.identity;
            NativeHomeUI.SyncJournalPosition(feats);
            Check(Placed() && featsWidget.transform.rotation == UnityEngine.Quaternion.identity,
                "a slot rotated " + slotAngle + " degrees leaves the icon's world rotation as it was before re-parenting");
        }
        // The slot's own rotation later changes (native animation): no per-frame rewrite of the local rotation.
        int rotWrites = featsWidget.transform.LocalRotationWrites;
        var keptLocal = featsWidget.transform.localRotation;
        fJournal.localRotation = UnityEngine.Quaternion.AngleAxisZ(90);
        NativeHomeUI.SyncJournalPosition(feats);
        NativeHomeUI.RefreshDrawer(feats, 0);
        Check(featsWidget.transform.LocalRotationWrites == rotWrites && featsWidget.transform.localRotation == keptLocal
            && featsWidget.transform.rotation == UnityEngine.Quaternion.AngleAxisZ(90) * keptLocal,
            "a later slot rotation change is followed, not rewritten");
        // Retail re-parks the widget under a rotated parent: its rotation is re-recorded and re-applied.
        rotParking.localRotation = UnityEngine.Quaternion.AngleAxisZ(90);
        featsWidget.transform.SetParent(rotParking, true);
        var parkedWorld = featsWidget.transform.rotation;
        NativeHomeUI.SyncJournalPosition(feats);
        Check(Placed() && featsWidget.transform.rotation == parkedWorld, "a retail re-park re-records and keeps the world rotation");
        fJournal.localRotation = UnityEngine.Quaternion.identity;
        featsWidget.transform.localRotation = UnityEngine.Quaternion.identity;
        int eventsBeforeClose = featsWidget.Events.Count;
        foreach (var state in new[] { Box.State.LOADING, Box.State.OPEN })
        {
            feats.CurrentState = state;
            fJournal.position += new UnityEngine.Vector3(0, -1, 0);
            NativeHomeUI.SyncJournalPosition(feats);
            // #489: a retail refresh mid-transition hides the template while the drawer is still on the HUB
            // screen; the label refresh (what the native refresh hooks run) counters it this frame and re-places
            // the icon, instead of letting it pop out at the mode click.
            featsWidget.Hide();
            NativeHomeUI.HideJournalLabels(feats, null);
            Check(NativeHomeUI.DrawerFeatsPresent(feats) && !NativeHomeUI.DrawerFeatsVisible(feats)
                && Placed() && !featsWidget.Hidden
                && !featsTemplate.IsDesiredHidden,
                "Feats follows the sliding drawer and survives the retail hide during " + state);
        }
        Check(featsWidget.Events.Count == eventsBeforeClose, "a transition state never re-enables Feats interaction");
        // Backing out to the main menu: the drawer hierarchy returns while the box is still loading, and the
        // icon comes back at once, already placed, instead of after the drawer settles on a later scan.
        drawerParent.gameObject.SetActive(false);
        featsWidget.Hide();
        feats.CurrentState = Box.State.LOADING;
        drawerParent.gameObject.SetActive(true);
        NativeHomeUI.HideJournalLabels(feats, null);
        Check(NativeHomeUI.DrawerShowsFeats(feats) && !NativeHomeUI.DrawerFeatsVisible(feats) && !featsWidget.Hidden
            && Placed(),
            "the returning drawer shows Feats immediately at its slot, before the drawer state settles");
        Check(featsWidget.Events.Count == eventsBeforeClose, "interaction still waits for the settled drawer");
        // The scene can already report its destination while the HUB's drawer is still on screen.
        var scene = SceneMgr.Get();
        try
        {
            feats.CurrentState = Box.State.HUB_WITH_DRAWER;
            scene.TransitionPending = true;
            Check(!NativeHomeUI.DrawerFeatsVisible(feats), "pending scene transition must not enable Feats");
            scene.TransitionPending = false;
            scene.FirePreLoad(SceneMgr.Mode.TOURNAMENT);
            scene.PreviousMode = SceneMgr.Mode.HUB;
            scene.Transitioning = true;
            featsWidget.Hide();
            NativeHomeUI.ShowJournalWidget(feats, null);
            Check(NativeHomeUI.DrawerShowsFeats(feats) && !NativeHomeUI.DrawerFeatsVisible(feats)
                && !featsWidget.Hidden && Placed(),
                "outgoing HUB transition keeps Feats with the visible drawer after the mode changes");
            Check(featsWidget.Events.Count == eventsBeforeClose, "scene transition must not enable Feats interaction");
            scene.NextMode = SceneMgr.Mode.TOURNAMENT;
            Check(NativeHomeUI.DrawerShowsFeats(feats), "outgoing destination can still be the next scene");
            scene.NextMode = SceneMgr.Mode.DRAFT;
            featsWidget.Hide();
            NativeHomeUI.ShowJournalWidget(feats, null);
            Check(featsWidget.Hidden, "a later transition between non-HUB modes must not revive Feats");
            scene.PreviousMode = SceneMgr.Mode.DRAFT;
            scene.NextMode = SceneMgr.Mode.HUB;
            NativeHomeUI.ShowJournalWidget(feats, null);
            Check(!featsWidget.Hidden && !NativeHomeUI.DrawerFeatsVisible(feats),
                "incoming HUB transition restores Feats with the drawer but not its input");
            drawerParent.gameObject.SetActive(false);
            featsWidget.Hide();
            NativeHomeUI.ShowJournalWidget(feats, null);
            Check(featsWidget.Hidden && !NativeHomeUI.DrawerShowsFeats(feats),
                "even on a HUB transition an absent drawer must not revive Feats");
            drawerParent.gameObject.SetActive(true);
            scene.Transitioning = false;
            featsWidget.Hide();
            NativeHomeUI.ShowJournalWidget(feats, null);
            Check(featsWidget.Hidden, "off HUB after the transition, retail hide remains in force");
        }
        finally
        {
            scene.PreviousMode = scene.NextMode = SceneMgr.Mode.INVALID;
            scene.Transitioning = scene.TransitionPending = false;
            scene.FirePreLoad(SceneMgr.Mode.HUB);
        }
        try
        {
            SceneMgr.Get().FirePreLoad(SceneMgr.Mode.TOURNAMENT);
            featsWidget.Hide();
            NativeHomeUI.HideJournalLabels(feats, null);
            Check(featsWidget.Hidden, "off Hub the retail hide stands and Feats stays hidden");
        }
        finally { SceneMgr.Get().FirePreLoad(SceneMgr.Mode.HUB); }
        drawerParent.gameObject.SetActive(false);
        Check(!NativeHomeUI.DrawerFeatsPresent(feats), "Feats disappears with the drawer hierarchy");
        JournalInteractionTests();
        NativeAchievements.HomeJournalReady = false;
        Console.WriteLine("PASS native home disabled modes, tooltip, decorative plate, drawer labels, spacing and pack badge adapter");
    }

    private static void JournalInteractionTests()
    {
        var box = new Box { CurrentState = Box.State.LOADING };
        var parent = new UnityEngine.Transform();
        var slot = new UnityEngine.Transform { name = NativeHomeUI.JournalSlotName, parent = parent };
        parent.Children.Add(slot);
        box.m_StoreButton.transform.parent.parent = parent;
        var template = new Hearthstone.UI.WidgetTemplate();
        var widget = new Hearthstone.UI.WidgetInstance { Widget = template };
        box.m_journalButtonWidget = widget;
        var resume = NativeHomeUI.DrawerInteraction;

        widget.TriggerEvent("DISABLE_INTERACTION"); // retail disables input while the drawer closes
        widget.Hide();
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(!widget.Hidden && widget.Events.Count == 1, "transition re-shows Feats without enabling input");
        var position = widget.transform.localPosition;
        var scale = widget.transform.localScale;
        box.CurrentState = Box.State.HUB_WITH_DRAWER;
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(widget.transform.localPosition == position && widget.transform.localScale == scale
            && widget.Events.SequenceEqual(new[] { "DISABLE_INTERACTION", "ENABLE_INTERACTION" }),
            "settling without motion restores interaction exactly once");
        for (int i = 0; i < 3; i++) resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(widget.Events.Count == 2, "settled frames do not repeatedly enable interaction");

        // A hook can re-show the widget before the per-frame updater; placement and the updater must not enable twice.
        box.CurrentState = Box.State.LOADING;
        resume.Update(box, false);
        widget.Hide();
        widget.transform.localPosition += new UnityEngine.Vector3(1, 0, 0);
        box.CurrentState = Box.State.HUB_WITH_DRAWER;
        NativeHomeUI.ShowJournalWidget(box, null);
        resume.Update(box, false);
        Check(widget.Events.Count == 3 && widget.Events.Last() == "ENABLE_INTERACTION",
            "a hooked settled re-show, placement and update enable interaction only once");
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(widget.Events.Count == 3, "re-show does not cause a second enable on the next frame");

        box.CurrentState = Box.State.LOADING;
        resume.Update(box, false);
        widget.transform.localPosition += new UnityEngine.Vector3(1, 0, 0);
        box.CurrentState = Box.State.HUB_WITH_DRAWER;
        NativeHomeUI.SyncJournalPosition(box);
        resume.Update(box, false);
        Check(widget.Events.Count == 4, "a placement before the frame update restores input only once");

        // If a new widget has not spawned its template yet, retry after it arrives, not on every frame thereafter.
        var replacement = new Hearthstone.UI.WidgetInstance();
        box.m_journalButtonWidget = replacement;
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(replacement.Events.Count == 0, "wait for the asynchronously spawned template");
        replacement.Widget = new Hearthstone.UI.WidgetTemplate();
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        resume.Update(box, NativeHomeUI.ShowJournalWidget(box, null));
        Check(replacement.Events.SequenceEqual(new[] { "ENABLE_INTERACTION" }),
            "the ready replacement is enabled once");

        // A placement before the template exists must not consume the obligation (PR review).
        var late = new Hearthstone.UI.WidgetInstance();
        box.m_journalButtonWidget = late;
        resume.Update(box, false);
        NativeHomeUI.SyncJournalPosition(box);
        late.Widget = new Hearthstone.UI.WidgetTemplate();
        resume.Update(box, false);
        Check(late.Events.SequenceEqual(new[] { "ENABLE_INTERACTION" }),
            "placement before the template arrives still restores input afterwards");
    }

    private static void Check(bool passed, string message) { if (!passed) throw new Exception(message); }
}

internal sealed class BoxDrawer : UnityEngine.Component
{
    public UnityEngine.Renderer Mesh;
    public UnityEngine.Renderer GetDrawerMesh() => Mesh;
}
internal enum UIEventType { PRESS, RELEASE, ROLLOVER, ROLLOUT }
internal static class UniversalInputManager
{
    public static bool UsePhoneUI;
}
// Feats needs the Unity client; this double carries the drawer flag and label NativeHomeUI reads.
internal static class NativeAchievements
{
    public static bool HomeJournalReady;
    public static string ButtonLabel => NativeStrings.Get("GLUE_PROGRESSION_ACHIEVEMENTS_TITLE", "Feats");
}
internal class PegUIElement : UnityEngine.Component
{
    private readonly HashSet<UIEventType> disabled = new();
    public readonly TooltipZone Tooltip = new();
    public bool DisabledVisual;
    public void SetEnabled(UIEventType type, bool enabled) { if (enabled) disabled.Remove(type); else disabled.Add(type); }
    public bool IsEnabled(UIEventType type) => !disabled.Contains(type);
    public new T GetComponent<T>() where T : class => Tooltip as T;
}
internal class BoxMenuButton : PegUIElement { public UnityEngine.Renderer m_ButtonMeshRenderer; public UnityEngine.Component m_TextMesh = null; public string Text = "Native mode"; public string GetText() => Text; public void SetText(string text) => Text = text; }
internal sealed class StoreButton : PegUIElement { public UberText m_storeText, m_storeClosedText; }
internal sealed class UberText : UnityEngine.Component { public string Text { get; set; } }
internal static class GameStrings
{
    public static string JournalText = "Journal";
    internal static readonly Dictionary<string, string> Translations = new();
    public static string Get(string key) => Translations.TryGetValue(key, out string value) ? value : key == "GLUE_JOURNAL" ? JournalText : key;
}
internal sealed class PackOpeningButton : BoxMenuButton
{
    public int Count;
    public bool BadgeVisible;
    public void SetPackCount(int count) { Count = count; BadgeVisible = count > 0; }
}
internal sealed class TooltipZone
{
    public string Body;
    public bool Visible;
    public bool IsShowingTooltip() => Visible;
    public void ShowBoxTooltip(string headline, string body, int index = 0) { Body = body; Visible = true; }
    public void HideTooltip() => Visible = false;
}
internal sealed class Box : UnityEngine.Component
{
    public BoxMenuButton m_PlayButton = new(), m_ArenaButton = new(), m_BattleGroundsButton = new(), m_GameModesButton = new(),
        m_CollectionButton = new();
    public StoreButton m_StoreButton = new();
    public PackOpeningButton m_OpenPacksButton = new();
    public UnityEngine.GameObject m_EmptyFourthButton = new();
    public UberText[] Texts = Array.Empty<UberText>();
    public BoxDrawer m_Drawer = null;
    public PegUIElement m_QuestLogButton = new();
    public Hearthstone.UI.Widget m_journalButtonWidget;
    public UnityEngine.Component JournalButton = null;
    public UnityEngine.Component GetOldJournalButton() => JournalButton;
    public override UnityEngine.Component[] GetComponentsInChildren(Type type, bool includeInactive) =>
        Texts.Where(t => type.IsAssignableFrom(t.GetType())).Cast<UnityEngine.Component>().Concat(base.GetComponentsInChildren(type, includeInactive)).ToArray();
    public void SetBoxButtonInteractions(bool enabled, BoxMenuButton button, bool updateText = false) => button.DisabledVisual = !enabled;
    public enum State { HUB_WITH_DRAWER, LOADING, OPEN }
    public State CurrentState = State.HUB_WITH_DRAWER;
    public State GetState() => CurrentState;
    public bool IsInStateWithButtons() => CurrentState != State.LOADING;
}
namespace UnityEngine
{
    internal struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => default;
        public static Vector3 one => new Vector3(1, 1, 1);
        public float sqrMagnitude => x * x + y * y + z * z;
        public float magnitude => MathF.Sqrt(sqrMagnitude);
        public static Vector3 operator /(Vector3 a, float k) => a * (1 / k);
        public static Vector3 operator +(Vector3 a, Vector3 b) => new Vector3(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 operator *(Vector3 a, float k) => new Vector3(a.x * k, a.y * k, a.z * k);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new Vector3(a.x - b.x, a.y - b.y, a.z - b.z);
        public static bool operator ==(Vector3 a, Vector3 b) => a.x == b.x && a.y == b.y && a.z == b.z;
        public static bool operator !=(Vector3 a, Vector3 b) => !(a == b);
        public override bool Equals(object o) => o is Vector3 v && v == this;
        public override int GetHashCode() => 0;
    }
    internal sealed class GameObject
    {
        public bool activeSelf = true;
        public Transform transform;
        public bool activeInHierarchy => activeSelf && (transform?.parent == null || transform.parent.gameObject.activeInHierarchy);
        public void SetActive(bool active) => activeSelf = active;
    }
    internal class Component
    {
        public Transform transform = new();
        public GameObject gameObject => transform.gameObject;
        public Component[] Components = Array.Empty<Component>();
        public object Extra;
        public T GetComponent<T>() where T : class => Extra as T;
        public virtual Component[] GetComponentsInChildren(Type type, bool includeInactive) =>
            Components.Where(c => type.IsAssignableFrom(c.GetType()) && (includeInactive || c.gameObject.activeInHierarchy)).ToArray();
    }
    internal struct Quaternion
    {
        public float x, y, z, w;
        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public static Quaternion identity => new Quaternion(0, 0, 0, 1);
        // Rotation about Z only (all the stub needs): degrees.
        public static Quaternion AngleAxisZ(float degrees)
        {
            float h = degrees * MathF.PI / 360f;
            return new Quaternion(0, 0, MathF.Sin(h), MathF.Cos(h));
        }
        public static Quaternion Inverse(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);
        public static Quaternion operator *(Quaternion a, Quaternion b) => new Quaternion(
            a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
            a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
            a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
            a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
        // Like Unity: equal when the rotations coincide (q and -q are the same rotation).
        public static bool operator ==(Quaternion a, Quaternion b) =>
            MathF.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w) > 0.999999f;
        public static bool operator !=(Quaternion a, Quaternion b) => !(a == b);
        public override bool Equals(object o) => o is Quaternion q && q == this;
        public override int GetHashCode() => 0;
    }
    internal sealed class Transform
    {
        public string name = "";
        public Transform parent;
        public readonly GameObject gameObject;
        public Vector3 position, localPosition, localScale, localEulerAngles;
        private Quaternion localRotationValue = Quaternion.identity;
        public int LocalRotationWrites;
        public Quaternion localRotation { get => localRotationValue; set { LocalRotationWrites++; localRotationValue = value; } }
        public Quaternion rotation
        {
            get => parent == null ? localRotation : parent.rotation * localRotation;
            set => localRotation = parent == null ? value : Quaternion.Inverse(parent.rotation) * value;
        }
        public Vector3 lossyScale = Vector3.one;
        public readonly List<Transform> Children = new();
        public Transform() : this(true) { }
        private Transform(bool makeParent)
        {
            gameObject = new GameObject { transform = this };
            if (makeParent) parent = new Transform(false);
        }
        public Transform Find(string name) => Children.FirstOrDefault(c => c.name == name);
        public int SetParentCalls;
        public void SetParent(Transform newParent, bool worldPositionStays)
        {
            SetParentCalls++;
            var world = rotation;
            parent?.Children.Remove(this);
            parent = newParent;
            newParent?.Children.Add(this);
            if (worldPositionStays) rotation = world;
        }
        public Vector3 InverseTransformVector(Vector3 value) => new Vector3(
            value.x / lossyScale.x, value.y / lossyScale.y, value.z / lossyScale.z);
        public IEnumerator<Transform> GetEnumerator() => Children.GetEnumerator();
        public bool IsChildOf(Transform other) => this == other || parent != null && parent.IsChildOf(other);
    }
    internal static class Time { public static float realtimeSinceStartup; }
    internal static class Mathf
    {
        public static float Max(float a, float b) => MathF.Max(a, b);
        public static float Round(float value) => MathF.Round(value);
    }
    internal sealed class Mesh { public string name; }
    internal sealed class MeshFilter { public Mesh sharedMesh; }
    internal struct Bounds { public Vector3 center, size; }
    internal sealed class Renderer : Component { public Bounds bounds; }
    internal sealed class TextMesh : Component { public string text { get; set; } }
}
namespace TMPro
{
    internal class TMP_Text : UnityEngine.Component { public string text { get; set; } }
}
namespace Hearthstone.UI
{
    internal class Widget : UnityEngine.Component
    {
        public bool IsInitialized = true;
        public bool Hidden;
        public readonly List<string> Events = new();
        public virtual void Hide() => Hidden = true;
        public virtual void Show() => Hidden = false;
        public void TriggerEvent(string name)
        {
            if (this is WidgetInstance { Widget: null }) return; // retail drops events sent before the template spawns
            Events.Add(name);
        }
    }
    internal sealed class WidgetTemplate : Widget
    {
        public bool IsDesiredHidden;
        public override void Show() { base.Show(); IsDesiredHidden = false; }
        public override void Hide() { base.Hide(); IsDesiredHidden = true; }
    }
    internal sealed class WidgetInstance : Widget
    {
        public Widget Widget { get; set; }
        public override void Hide() { base.Hide(); Widget?.Hide(); }
        public override void Show() { base.Show(); Widget?.Show(); }
    }
}
