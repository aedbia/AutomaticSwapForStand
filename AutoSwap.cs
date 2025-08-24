using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;
using Verse;
using Verse.AI;

namespace AutomaticSwap
{
    public class AutoSwapMod : Mod
    {
        ModSettings settings;
        List<JobDef> jobDefs = new List<JobDef>();
        Vector2 sc = Vector2.zero;
        QuickSearchWidget qsWidget = new QuickSearchWidget();
        bool refliter = true;
        public AutoSwapMod(ModContentPack content) : base(content)
        {
            settings = GetSettings<AutoSwapSettings>();
        }
        public override void DoSettingsWindowContents(Rect inRect)
        {
            Rect rect = inRect.TopPart(0.9f);
            Rect rect1 = inRect.BottomPart(0.1f);
            DoSettingsJobContents(rect);
            Listing_Standard ls = new Listing_Standard();
            ls.Begin(rect1);
            string buffer = AutoSwapSettings.duration.ToString();
            ls.Label("SwapTime".Translate());
            ls.IntEntry(ref AutoSwapSettings.duration, ref buffer);
            ls.End();
        }
        public void DoSettingsJobContents(Rect inRect)
        {
            if (refliter)
            {
                jobDefs = DefDatabase<JobDef>.AllDefs.ToList();
                jobDefs.RemoveAll(a => (!qsWidget.filter.Matches(a.defName) && !qsWidget.filter.Matches(a.reportString)) || a == JobDefOf.Wait_MaintainPosture || a == ASJobsDefOf.AutoSwapOutfitToStand);
                refliter = false;
            }
            Rect rect0 = new Rect(inRect.x, inRect.y, inRect.width, 30f);
            var lr = rect0.LeftHalf();
            Widgets.Label(lr, "eliminate_Jobs".Translate());
            if (Mouse.IsOver(lr))
            {
                TooltipHandler.TipRegion(lr, "eliminateDisc".Translate());
            }
            qsWidget.OnGUI(rect0.RightHalf(), () => refliter = true, () => refliter = true);
            Rect rect1 = new Rect(inRect.x, inRect.y + 35f, inRect.width, inRect.height - 35f);
            Widgets.DrawWindowBackground(rect1);
            if (jobDefs.NullOrEmpty())
            {
                qsWidget.noResultsMatched = true;
                return;
            }
            else
            {
                qsWidget.noResultsMatched = false;
            }
            Rect rect = rect1.ContractedBy(5f);
            Rect view = new Rect(0, 0, rect.width - 17f, jobDefs.Count * 35f);
            Rect laRect = new Rect(0, 0, view.width, 30f);
            Widgets.BeginScrollView(rect, ref sc, view);
            for (int i = 0; i < jobDefs.Count; i++)
            {
                JobDef jobDef = jobDefs[i];
                bool has = AutoSwapSettings.eliminateJobs.Contains(jobDef.defName);
                if (i%2 == 0)
                {
                    Widgets.DrawBoxSolid(laRect,Widgets.MenuSectionBGFillColor);
                }
                Widgets.LabelFit(laRect.LeftPart(0.4f),jobDef.defName);
                if (Widgets.RadioButtonLabeled(laRect.RightPart(0.6f), jobDef.reportString, has))
                {
                    if (has)
                    {
                        AutoSwapSettings.eliminateJobs.Remove(jobDef.defName);
                    }
                    else
                    {
                        AutoSwapSettings.eliminateJobs.Add(jobDef.defName);
                    }
                }
                laRect.y += 35f;
            }
            Widgets.EndScrollView();
        }
        public override string SettingsCategory()
        {
            return "AutomaticSwap".Translate();
        }
    }
    public class AutoSwapSettings : ModSettings
    {
        public static List<string> eliminateJobs = new List<string>();
        public static int duration = 60;

        public override void ExposeData()
        {
            Scribe_Values.Look(ref duration, "duration", 60);
            Scribe_Collections.Look(ref eliminateJobs, "eliminateJobs", LookMode.Value);
            if (eliminateJobs == null)
            {
                eliminateJobs = new List<string>();
            }
        }
    }
    public class AutoSwapComp : ThingComp
    {
        public bool work = false;
        public static List<AutoSwapComp> comps = new List<AutoSwapComp>();
        private CompAssignableToPawn_AutoSwap assignComp;
        private Building_OutfitStand __outfitStand;
        internal int boundAreaID = -1;
        internal bool workGetIntoArea = true;
        internal bool workGetOutArea = true;
        internal bool whenNoVacuum = false;
        internal bool whenInDoor = false;
        internal bool isBoundOurside = true;
        internal List<ThingDef> boundApparels = new List<ThingDef>();
        internal bool toStand = false;
        internal bool toPawn = false;

        public Area BoundArea
        {
            get
            {
                var areas = Find.CurrentMap?.areaManager?.AllAreas;
                if (areas.NullOrEmpty())
                {
                    return null;
                }
                else
                {
                    if (boundAreaID != -1)
                    {
                        var area = areas.FirstOrDefault(x => x.ID == boundAreaID);
                        return area;
                    }
                    return null;
                }
            }
        }

        public Building_OutfitStand OutfitStand
        {
            get
            {
                if (__outfitStand == null && parent != null && parent is Building_OutfitStand)
                {
                    __outfitStand = parent as Building_OutfitStand;
                }
                return __outfitStand;
            }
        }

        public AutoSwapComp()
        {
            comps.Add(this);
        }

        public bool WithPawn(Pawn pawn)
        {
            if (assignComp == null && OutfitStand != null)
            {
                assignComp = OutfitStand.GetComp<CompAssignableToPawn_AutoSwap>();
            }
            return assignComp != null && assignComp.AssignedPawns.Contains(pawn);
        }
        public bool TryGetJob(Pawn pawn, Job innerJob, out Job preJob, bool skipJobCheck = false)
        {
            bool start = false;
            bool ba = BoundArea != null;
            Job job  = null;
            if (work && pawn != null && pawn.apparel != null && pawn.apparel.WornApparel != null
            && innerJob != null && OutfitStand != null && OutfitStand.HeldItems != null
            && pawn.CanReach(OutfitStand, PathEndMode.InteractionCell, Danger.None)
            && !boundApparels.NullOrEmpty() && (ba || whenInDoor || whenNoVacuum))
            {
                Map map = pawn.MapHeld;
                bool con = map != null;
                if (con)
                {
                    bool targetInArea = (ba && !innerJob.AnyTargetOutsideArea(BoundArea)) ||
                                        (whenInDoor && !AnyTargetOutside(innerJob, map));
                    if (whenNoVacuum)
                    {
                        if (map.Biome.inVacuum)
                        {
                            targetInArea = !AnyTargetOutside(innerJob, map, true);
                        }
                        else
                        {
                            con = false;
                        }
                    }
                    if (con)
                    {
                        List<Apparel> pawnApparel = pawn.apparel.WornApparel;
                        List<Apparel> heldItem = OutfitStand.HeldItems
                            .Where(x => x is Apparel)
                            .Select(x => (x as Apparel)).ToList();
                        List<ThingDef> boundApparel = boundApparels;
                        bool notNull = pawnApparel != null;
                        if (workGetOutArea && !targetInArea && notNull)
                        {
                            start = isBoundOurside ? OutsideGetJob(pawn, heldItem)
                                : InsideGetJob(pawn, heldItem);
                        }
                        else if (workGetIntoArea && targetInArea && notNull)
                        {
                            start = isBoundOurside ? InsideGetJob(pawn, heldItem)
                                : OutsideGetJob(pawn, heldItem);
                        }
                    }

                }

            }
            if (start)
            {
                job = JobMaker.MakeJob(ASJobsDefOf.AutoSwapOutfitToStand, OutfitStand);
            }
            else
            {
                job = null;
            }
            if (job == null)
            {
                preJob = null;
                return false;
            }
            else
            {
                preJob = job;
                return true;
            }
        }
        public bool AnyTargetOutside(Job job0, Map map, bool checkVacuum = false)
        {
            if (IsTargetOutsideOrInVacuum(job0.targetA, map, checkVacuum)
                || IsTargetOutsideOrInVacuum(job0.targetB, map, checkVacuum)
                || IsTargetOutsideOrInVacuum(job0.targetC, map, checkVacuum))
            {
                return true;
            }

            if (job0.targetQueueA != null)
            {
                foreach (LocalTargetInfo item in job0.targetQueueA)
                {
                    if (IsTargetOutsideOrInVacuum(item, map, checkVacuum))
                    {
                        return true;
                    }
                }
            }
            if (job0.targetQueueB != null)
            {
                foreach (LocalTargetInfo item2 in job0.targetQueueB)
                {
                    if (IsTargetOutsideOrInVacuum(item2, map, checkVacuum))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private bool IsTargetOutsideOrInVacuum(LocalTargetInfo item, Map map, bool checkVacuum = false)
        {
            return item != null && item.Cell.InBounds(map) && (checkVacuum ? item.Cell.GetVacuum(map) > 0.5f : item.Cell.UsesOutdoorTemperature(map));
        }

        private bool OutsideGetJob(Pawn pawn, List<Apparel> heldItem)
        {
            if (!heldItem.NullOrEmpty() && !boundApparels.NullOrEmpty())
            {
                int count = 0;
                var pawnApparel = pawn.apparel?.WornApparel;
                if (pawnApparel == null)
                {
                    return false;
                }
                bool empty = pawnApparel.Count == 0;
                foreach (var apparel in heldItem)
                {
                    if (boundApparels.Contains(apparel.def)
                        && apparel.PawnCanWear(pawn)
                        && ApparelUtility.HasPartsToWear(pawn, apparel.def)
                        && (!CompBiocodable.IsBiocoded(apparel) || CompBiocodable.IsBiocodedFor(apparel, pawn)))
                    {
                        if (empty)
                        {
                            count++;
                        }
                        else
                        {
                            bool flag = true;
                            foreach (var apparel2 in pawn.apparel.WornApparel)
                            {
                                if (apparel2.def == apparel.def)
                                {
                                    flag = false;
                                    break;
                                }
                                if (!ApparelUtility.CanWearTogether(apparel2.def, apparel.def, pawn.RaceProps.body))
                                {
                                    if (pawn.apparel.IsLocked(apparel2))
                                    {
                                        flag = false;
                                        break;
                                    }
                                }
                            }
                            if (flag)
                            {
                                count++;
                            }
                        }
                    }
                }
                if (count > 0)
                {
                    toPawn = true;
                    toStand = false;
                    return true;
                }
            }
            return false;
        }

        private bool InsideGetJob(Pawn pawn, List<Apparel> heldItem)
        {
            var pawnApparel = pawn.apparel?.WornApparel;
            if (pawnApparel == null)
            {
                return false;
            }
            if (pawnApparel.Count != 0 && !boundApparels.NullOrEmpty())
            {
                bool empty = heldItem.Count == 0;
                int count = 0;
                //Log.Warning("1");
                foreach (var apparel in pawnApparel)
                {
                    if (pawn.apparel.IsLocked(apparel) || !boundApparels.Contains(apparel.def) || (!empty && heldItem.Any(a => a.def == apparel.def)))
                    {
                        continue;
                    }
                    count++;
                }
                if (count > 0)
                {
                    toPawn = false;
                    toStand = true;
                    return true;
                }
            }
            return false;
        }
        public static IEnumerable<AutoSwapComp> GetComp(Pawn pawn)
        {
            return comps.Where((AutoSwapComp c) => c.WithPawn(pawn));
        }

        public override void PostExposeData()
        {
            Scribe_Values.Look(ref work, "work", false);
            Scribe_Values.Look(ref workGetOutArea, "workGetOutArea", true);
            Scribe_Values.Look(ref workGetIntoArea, "workGetIntoArea", true);
            Scribe_Values.Look(ref isBoundOurside, "isBoundOurside", true);
            Scribe_Values.Look(ref whenNoVacuum, "whenNoVacuum", false);
            Scribe_Values.Look(ref whenInDoor, "whenInDoor", false);
            Scribe_Values.Look(ref boundAreaID, "boundAreaID", -1);
            Scribe_Collections.Look(ref boundApparels, "boundApparels", LookMode.Def);
            if (boundApparels == null)
            {
                boundApparels = new List<ThingDef>();
            }
        }

        public override IEnumerable<Gizmo> CompGetGizmosExtra()
        {
            yield return new Command_Action()
            {
                defaultLabel = "Swap_Settings".Translate(),
                icon = ContentFinder<Texture2D>.Get("UI/Commands/AutoSwapOutfits", true),
                action = delegate
                {
                    if (OutfitStand != null)
                    {
                        if (boundApparels == null)
                        {
                            boundApparels = new List<ThingDef>();
                        }
                        var pawns = OutfitStand.GetComp<CompAssignableToPawn_AutoSwap>().AssignedPawns;
                        var pawn = pawns.Any() ? pawns.First() : null;
                        if (pawn != null && pawn.apparel != null)
                        {
                            var list = OutfitStand.HeldItems.Where(x => (x is Apparel apparel) && apparel.PawnCanWear(pawn)
                                && ApparelUtility.HasPartsToWear(pawn, apparel.def)
                                && (!CompBiocodable.IsBiocoded(apparel) || CompBiocodable.IsBiocodedFor(apparel, pawn)))
                            .Select(x => x as Apparel).ToList();
                            if (!pawn.apparel.WornApparel.NullOrEmpty() && !boundApparels.NullOrEmpty())
                            {
                                list.AddRange(pawn.apparel.WornApparel.Where(a => boundApparels.Contains(a.def)));
                            }
                            Find.WindowStack.Add(new AutoSwapCompWindows(this, list, pawn));
                        }
                    }
                }
            };
        }
    }

    public class AutoSwapCompWindows : Window
    {
        private readonly AutoSwapComp comp;
        private readonly List<Area> areas;
        private Vector2 scrollPosition = Vector2.zero;
        private Vector2 scrollPosition1 = Vector2.zero;
        private readonly List<Apparel> apparels;
        private static GUIStyle GUIStyleMM;
        string boundAreaName = "";
        private readonly Pawn pawn;
        public override Vector2 InitialSize => new Vector2(400f, 800f);
        public AutoSwapCompWindows(AutoSwapComp comp, List<Apparel> apparels, Pawn pawn)
        {

            areas = Find.CurrentMap?.areaManager?.AllAreas;
            doCloseButton = true;
            closeOnClickedOutside = true;
            draggable = true;
            doCloseX = true;
            this.comp = comp;
            this.apparels = apparels;
            this.pawn = pawn;
            GUIStyleMM = new GUIStyle(Text.CurFontStyle)
            {
                alignment = TextAnchor.MiddleCenter
            };
        }
        public override void DoWindowContents(Rect inRect)
        {
            Rect rect1 = new Rect(inRect.x, inRect.y + 5f, inRect.width, 30);
            Widgets.CheckboxLabeled(rect1, "Enable".Translate(), ref comp.work);
            rect1.y += 35;
            Widgets.CheckboxLabeled(rect1, "workGetIntoArea".Translate(), ref comp.workGetIntoArea);
            rect1.y += 35;
            Widgets.CheckboxLabeled(rect1, "workGetOutArea".Translate(), ref comp.workGetOutArea);
            rect1.y += 35;
            //var str = comp.boundApparels.NullOrEmpty() ? " " : string.Join(", ", comp.boundApparels);
            Widgets.DrawBoxSolid(rect1, Widgets.MenuSectionBGFillColor);
            GUI.Label(rect1, "Bound".Translate() + "Zone".Translate() + $"[{boundAreaName}]", GUIStyleMM);
            if (Mouse.IsOver(rect1))
            {
                TooltipHandler.TipRegion(rect1, "BoundZoneDisc".Translate());
            }
            float height = (inRect.height - rect1.y - 90f) / 2 - 40f;
            Rect rect2 = new Rect(inRect.x + 2f, rect1.y + 35f, inRect.width - 4f, height);
            DoWindowScrollArea(rect2);
            rect2.y += height + 5f;
            rect1.y = rect2.y;
            Widgets.DrawBoxSolid(rect1, Widgets.MenuSectionBGFillColor);
            GUI.Label(rect1, "Bound".Translate() + "Apparel".Translate(), GUIStyleMM);
            if (Mouse.IsOver(rect1))
            {
                TooltipHandler.TipRegion(rect1, "BoundApparelDisc".Translate());
            }
            rect1.y += 35;
            if (Mouse.IsOver(rect1))
            {
                TooltipHandler.TipRegion(rect1, "isBoundOursideDisc".Translate());
            }
            Widgets.CheckboxLabeled(rect1, "isBoundOurside".Translate(), ref comp.isBoundOurside);

            rect2.y = rect1.y + rect1.height + 5f;
            DoWindowScrollApparel(rect2);
        }
        public void DoWindowScrollApparel(Rect inRect)
        {
            bool a0 = apparels.NullOrEmpty();
            Widgets.DrawWindowBackground(inRect.ExpandedBy(2f));
            if (a0)
            {
                return;
            }
            string r = "Remove".Translate();
            string b = "Bound".Translate();
            var viewRect = new Rect(0, 0, inRect.width - 17, 35f * areas.Count);
            var ar = new Rect(0, 0, viewRect.width, 30f);
            var labLoc = new Rect(35, 0, viewRect.width - 125, 30);
            var iconLoc = new Rect(0, 0, 30, 30);
            var butLoc = new Rect(labLoc.x + labLoc.width, 0, 90, 30);
            Widgets.BeginScrollView(inRect, ref scrollPosition1, viewRect);
            for (int i = 0; i < apparels.Count; i++)
            {
                Apparel ap = apparels[i];
                bool isSelected = comp.boundApparels.Contains(ap.def);
                if (isSelected)
                {
                    Widgets.DrawHighlightSelected(ar);
                }
                Widgets.DrawHighlightIfMouseover(ar);
                Widgets.ThingIcon(iconLoc, ap);
                Widgets.Label(labLoc, ap.LabelCap);
                string text = isSelected ? r : b;
                if (Widgets.ButtonText(butLoc, text))
                {
                    if (isSelected)
                    {
                        comp.boundApparels.Remove(ap.def);
                    }
                    else
                    {
                        comp.boundApparels.RemoveAll(x => x == null || !ApparelUtility.CanWearTogether(ap.def, x, pawn?.RaceProps?.body ?? BodyDefOf.Human));
                        comp.boundApparels.Add(ap.def);
                    }
                }
                labLoc.y += 35;
                iconLoc.y += 35;
                butLoc.y += 35;
                ar.y += 35;
            }
            Widgets.EndScrollView();
        }
        public void DoWindowScrollArea(Rect inRect)
        {
            string bName = "";
            if (areas.NullOrEmpty())
            {
                return;
            }
            Widgets.DrawWindowBackground(inRect.ExpandedBy(2f));
            string r = "Remove".Translate();
            string b = "Bound".Translate();
            var viewRect = new Rect(0, 0, inRect.width - 17, 35f * (areas.Count + 2));
            var ar = new Rect(0, 0, viewRect.width, 30f);
            var labLoc = new Rect(35, 0, viewRect.width - 125, 30);
            var iconLoc = new Rect(0, 0, 30, 30);
            var butLoc = new Rect(labLoc.x + labLoc.width, 0, 90, 30);
            Widgets.BeginScrollView(inRect, ref scrollPosition, viewRect);
            for (int i = 0; i < areas.Count; i++)
            {
                Area area = areas[i];
                bool isSelected = area.ID == comp.boundAreaID;
                if (isSelected)
                {
                    Widgets.DrawHighlightSelected(ar);
                }
                Widgets.DrawHighlightIfMouseover(ar);
                if (area.ColorTexture != null)
                {
                    GUI.DrawTexture(iconLoc, area.ColorTexture);
                }
                Widgets.Label(labLoc, area.Label);
                if (isSelected)
                {
                    bName = area.Label;
                }
                string text = isSelected ? r : b;
                if (Widgets.ButtonText(butLoc, text))
                {
                    if (isSelected)
                    {
                        comp.boundAreaID = -1;
                    }
                    else
                    {
                        comp.boundAreaID = area.ID;
                        comp.whenInDoor = false;
                        comp.whenNoVacuum = false;
                    }
                }
                labLoc.y += 35;
                iconLoc.y += 35;
                butLoc.y += 35;
                ar.y += 35;
            }
            if (comp.whenInDoor)
            {
                Widgets.DrawHighlightSelected(ar);
            }
            Widgets.DrawHighlightIfMouseover(ar);
            GUI.DrawTexture(iconLoc, BaseContent.GreyTex);
            string name0 = "IndoorReigon".Translate();
            Widgets.Label(labLoc, name0);
            string text0 = comp.whenInDoor ? r : b;
            if (comp.whenInDoor)
            {
                bName = name0;
            }
            if (Widgets.ButtonText(butLoc, text0))
            {
                comp.whenInDoor = !comp.whenInDoor;
                if (comp.whenInDoor)
                {
                    comp.boundAreaID = -1;
                    comp.whenNoVacuum = false;
                }
            }
            labLoc.y += 35;
            iconLoc.y += 35;
            butLoc.y += 35;
            ar.y += 35;
            if (comp.whenNoVacuum)
            {
                Widgets.DrawHighlightSelected(ar);
            }
            Widgets.DrawHighlightIfMouseover(ar);
            GUI.DrawTexture(iconLoc, BaseContent.BlackTex);
            string name1 = "NoVacuumReigon".Translate();
            Widgets.Label(labLoc, name1);
            string text1 = comp.whenNoVacuum ? r : b;
            if (comp.whenNoVacuum)
            {
                bName = name1;
            }
            if (Widgets.ButtonText(butLoc, text1))
            {
                comp.whenNoVacuum = !comp.whenNoVacuum;
                if (comp.whenNoVacuum)
                {
                    comp.boundAreaID = -1;
                    comp.whenInDoor = false;
                }
            }
            Widgets.EndScrollView();
            boundAreaName = bName;
        }
    }

    public class JobDriver_AutoUseOutfitStand : JobDriver
    {
        private int duration;

        private bool toStand = false;
        private bool toPawn = false;
        private HashSet<Apparel> wornApparelToTransferToStand;
        private HashSet<Apparel> standApparelToTransferToPawn;
        private List<ThingDef> boundApparels;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref duration, "duration", 0);
            Scribe_Values.Look(ref toStand, "toStand", false);
            Scribe_Values.Look(ref toPawn, "toPawn", false);
            Scribe_Collections.Look(ref wornApparelToTransferToStand, "wornApparelToTransferToStand", LookMode.Reference);
            Scribe_Collections.Look(ref standApparelToTransferToPawn, "standApparelToTransferToPawn", LookMode.Reference);
        }
        private Building_OutfitStand OutfitStand => (Building_OutfitStand)job.targetA.Thing;
        public override void Notify_Starting()
        {
            base.Notify_Starting();
            standApparelToTransferToPawn = new HashSet<Apparel>();
            wornApparelToTransferToStand = new HashSet<Apparel>();
            duration = 0;
            if (pawn == null || pawn.apparel == null)
            {
                return;
            }
            if (OutfitStand != null)
            {
                AutoSwapComp comp = OutfitStand.GetComp<AutoSwapComp>();
                if (comp != null)
                {
                    if (!toStand && !toPawn)
                    {
                        toStand = comp.toStand;
                        toPawn = comp.toPawn;
                    }
                    if (boundApparels == null && !comp.boundApparels.NullOrEmpty())
                    {
                        boundApparels = comp.boundApparels.ListFullCopy();
                    }
                    if (!boundApparels.NullOrEmpty())
                    {
                        List<Apparel> held;
                        if (OutfitStand.HeldItems.Any())
                        {
                            held = OutfitStand.HeldItems
                                .Where(x => x is Apparel)
                                .Select(x => x as Apparel).ToList();
                        }
                        else
                        {
                            held = new List<Apparel>();
                        }
                        if (toPawn)
                        {
                            if (!held.NullOrEmpty())
                            {
                                bool notNull = !pawn.apparel.WornApparel.NullOrEmpty();
                                foreach (Apparel item in held)
                                {
                                    if (!boundApparels.Contains(item.def) || (notNull && pawn.apparel.WornApparel.Any(a => a.def == item.def)))
                                    {
                                        continue;
                                    }
                                    if (item.PawnCanWear(pawn)
                                        && ApparelUtility.HasPartsToWear(pawn, item.def)
                                        && (!CompBiocodable.IsBiocoded(item) || CompBiocodable.IsBiocodedFor(item, pawn)))
                                    {
                                        bool flag = true;
                                        List<Apparel> notAdd = new List<Apparel>();
                                        foreach (Apparel apparel in pawn.apparel.WornApparel)
                                        {
                                            if (!ApparelUtility.CanWearTogether(apparel.def, item.def, pawn.RaceProps.body))
                                            {
                                                if (pawn.apparel.IsLocked(apparel))
                                                {
                                                    flag = false;
                                                    break;
                                                }
                                                notAdd.Add(apparel);
                                                wornApparelToTransferToStand.Add(apparel);
                                            }
                                        }
                                        if (flag)
                                        {
                                            standApparelToTransferToPawn.Add(item);
                                        }
                                        else if (notAdd.Count != 0)
                                        {
                                            foreach (var apparel in notAdd)
                                            {
                                                wornApparelToTransferToStand.Remove(apparel);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        else if (toStand)
                        {
                            if (!pawn.apparel.WornApparel.NullOrEmpty())
                            {
                                bool heldNotNull = !held.NullOrEmpty();
                                foreach (Apparel apparel in pawn.apparel.WornApparel)
                                {
                                    if (pawn.apparel.IsLocked(apparel) || !boundApparels.Contains(apparel.def) || (heldNotNull && held.Any(a => a.def == apparel.def)))
                                    {
                                        continue;
                                    }
                                    bool flag = true;
                                    List<Apparel> notAdd = new List<Apparel>();
                                    foreach (Apparel item in held)
                                    {
                                        if (!ApparelUtility.CanWearTogether(item.def, apparel.def, pawn.RaceProps.body))
                                        {
                                            if (item.PawnCanWear(pawn)
                                                && ApparelUtility.HasPartsToWear(pawn, item.def)
                                                && (!CompBiocodable.IsBiocoded(item) || CompBiocodable.IsBiocodedFor(item, pawn)))
                                            {
                                                notAdd.Add(item);
                                                standApparelToTransferToPawn.Add(item);
                                            }
                                            else
                                            {
                                                flag = false;
                                                break;
                                            }

                                        }
                                    }
                                    if (flag)
                                    {
                                        wornApparelToTransferToStand.Add(apparel);
                                    }
                                    else if (notAdd.Count != 0)
                                    {
                                        foreach (var apparel1 in notAdd)
                                        {
                                            standApparelToTransferToPawn.Remove(apparel1);
                                        }
                                    }
                                }
                            }
                        }
                    }
                    duration = AutoSwapSettings.duration;
                }
            }
        }
        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.FailOnBurningImmobile(TargetIndex.A);
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.InteractionCell).FailOnDespawnedNullOrForbidden(TargetIndex.A);
            Toil toil1 = ToilMaker.MakeToil("MakeNewToils");
            toil1.WithProgressBarToilDelay(TargetIndex.A);
            toil1.defaultCompleteMode = ToilCompleteMode.Delay;
            toil1.defaultDuration = duration;
            yield return toil1;
            Toil toil2 = ToilMaker.MakeToil("MakeNewToils");
            toil2.AddFinishAction(DoTransfer);
            toil2.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return toil2;
        }

        private void DoTransfer()
        {
            /*DateTime now = DateTime.Now;
            while ((!pawn.Spawned||!OutfitStand.Spawned)&& (DateTime.Now - now).TotalSeconds > 10)
            {
                Thread.Sleep(10);
            }*/
            List<Apparel> add = new List<Apparel>();
            foreach (Apparel item in wornApparelToTransferToStand)
            {
                if (pawn.apparel.Contains(item))
                {
                    add.Add(item);
                    pawn.apparel.Remove(item);
                }
            }
            foreach (Apparel item2 in standApparelToTransferToPawn)
            {
                if (OutfitStand.HeldItems.Contains(item2))
                {
                    OutfitStand.RemoveApparel(item2);
                    pawn.apparel.Wear(item2);
                    //pawn.outfits.forcedHandler.SetForced(item2, forced: true);
                }
            }
            foreach (Apparel item3 in add)
            {
                if (!OutfitStand.HeldItems.Contains(item3))
                {
                    OutfitStand.AddApparel(item3);
                }
            }
            standApparelToTransferToPawn.Clear();
            wornApparelToTransferToStand.Clear();
            toPawn = false;
            toStand = false;
        }

        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            return pawn.Reserve(job.targetA, job, 1, -1, null, errorOnFailed);
        }
    }

    public class CompAssignableToPawn_AutoSwap : CompAssignableToPawn
    {

        public override IEnumerable<Pawn> AssigningCandidates
        {
            get
            {
                if (!parent.Spawned)
                {
                    return Enumerable.Empty<Pawn>();
                }
                return parent.Map.mapPawns.FreeColonistsAndPrisoners.OrderByDescending(delegate (Pawn p)
                {
                    if (!CanAssignTo(p).Accepted)
                    {
                        return 0;
                    }
                    return (!IdeoligionForbids(p)) ? 1 : 0;
                }).ThenBy((Pawn p) => p.LabelShort);
            }
        }
        protected override bool CanSetUninstallAssignedPawn(Pawn pawn)
        {
            return pawn != null && !AssignedAnything(pawn) && (bool)CanAssignTo(pawn);
        }

        public override void TryUnassignPawn(Pawn pawn, bool sort = true, bool uninstall = false)
        {
            base.TryUnassignPawn(pawn, sort, uninstall);
        }

        public override AcceptanceReport CanAssignTo(Pawn pawn)
        {
            if (pawn != null && pawn.IsColonist)
            {
                return AcceptanceReport.WasAccepted;
            }
            return AcceptanceReport.WasRejected;
        }

        public override void TryAssignPawn(Pawn pawn)
        {
            int max = MaxAssignedPawnsCount < 1 ? 1 : MaxAssignedPawnsCount;
            while (assignedPawns != null && assignedPawns.Count >= max)
            {
                assignedPawns.RemoveAt(assignedPawns.Count - 1);
            }
            base.TryAssignPawn(pawn);
        }
    }

    [DefOf]
    public static class ASJobsDefOf
    {
        public static JobDef AutoSwapOutfitToStand;
    }

    [StaticConstructorOnStartup]
    public static class HarmonyPatchesAutoSwap
    {
        static JobDef[] skipDefs =
        {
            ASJobsDefOf.AutoSwapOutfitToStand,
            JobDefOf.Wait_MaintainPosture,
            //JobDefOf.Wait_Combat
        };
        static HarmonyPatchesAutoSwap()
        {
            Harmony harmony = new Harmony("ab.autoswap");
            MethodInfo method = AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryTakeOrderedJob));
            if (method != null)
            {
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(HarmonyPatchesAutoSwap), nameof(PrefixTryTakeOrderedJob)),
                    postfix: new HarmonyMethod(typeof(HarmonyPatchesAutoSwap), nameof(PostfixTryTakeOrderedJob)));
            }
            MethodInfo method0 = AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.TryOpportunisticJob));
            if (method0 != null)
            {
                harmony.Patch(method0, prefix: new HarmonyMethod(typeof(HarmonyPatchesAutoSwap), nameof(PrefixTryOpportunisticJob)),
                    postfix: new HarmonyMethod(typeof(HarmonyPatchesAutoSwap), nameof(PostfixTryOpportunisticJob)));
            }
        }

        public static void PostfixTryOpportunisticJob(Job finalizerJob, Job job, bool __state, ref Job __result)
        {
            if (__state && finalizerJob != null && __result == null)
            {
                __result = finalizerJob;
                Log.Warning(job.def.defName);
            }
        }

        private static void PrefixTryOpportunisticJob(ref Job finalizerJob, Job job, ref bool __state, Pawn_JobTracker __instance, Pawn ___pawn)
        {
            __state = false;
            var list = AutoSwapSettings.eliminateJobs;
            if (finalizerJob != null || skipDefs.Contains(job.def)
                || (!list.NullOrEmpty() && list.Contains(job.def.defName)))
            {
                return;
            }
            //job.def.allowOpportunisticPrefix = true;
            Pawn pawn = ___pawn;
            var comps = AutoSwapComp.GetComp(pawn);
            Job preJob = null;
            if (comps != null && comps.Count() > 0)
            {
                foreach (var c in comps)
                {
                    if (preJob == null)
                    {
                        c.TryGetJob(pawn, job, out preJob);
                    }
                }
            }
            if (preJob != null)
            {
                finalizerJob = preJob;
                __state = true;
            }
        }

        public static void PostfixTryTakeOrderedJob(Job job, JobTag? tag, bool requestQueueing, Job __state, Pawn_JobTracker __instance, Pawn ___pawn, ref bool __result)
        {
            Pawn_JobTracker tracker = __instance;
            Job postJob = __state;
            if (__result && postJob != null)
            {
                var curJob = tracker.curJob;
                bool debugLog = tracker.debugLog;
                if (debugLog)
                {
                    tracker.DebugLogEvent("Job expire");
                }
                job.playerForced = true;
                TryTakeOrderedJob(___pawn, tracker, postJob, tracker.debugLog, tag);
            }
        }

        public static void PrefixTryTakeOrderedJob(ref Job job, JobTag? tag, bool requestQueueing, ref Job __state, Pawn_JobTracker __instance, Pawn ___pawn)
        {
            var list = AutoSwapSettings.eliminateJobs;
            if (skipDefs.Contains(job.def)
                || (!list.NullOrEmpty() && list.Contains(job.def.defName)))
            {
                return;
            }
            Pawn_JobTracker tracker = __instance;
            Pawn pawn = ___pawn;
            var preJob = GetPreJob(pawn, job);
            if (preJob != null)
            {
                if (!requestQueueing)
                {
                    tracker.jobQueue.RemoveAll(pawn, j => j.def != preJob.def);
                }
                __state = job.Clone();
                job = preJob;
            }
            else
            {
                __state = null;
            }
        }
        internal static Job GetPreJob(Pawn pawn, Job postJob)
        {
            var comps = AutoSwapComp.GetComp(pawn);
            Job preJob = null;
            //Log.Warning("working!");
            if (comps != null && comps.Count() > 0)
            {
                foreach (var c in comps)
                {
                    if (preJob == null)
                    {
                        c.TryGetJob(pawn, postJob, out preJob);
                    }
                }
            }
            return preJob;
        }

        internal static bool TryTakeOrderedJob(Pawn pawn, Pawn_JobTracker jobs, Job job, bool debugLog, JobTag? tag = JobTag.Misc)
        {
            if (pawn.mindState.IsIdle || pawn.CurJob == null || pawn.CurJob.def.isIdle)
            {
                pawn.stances.CancelBusyStanceSoft();
                if (debugLog)
                {
                    jobs.DebugLogEvent("    Queueing job");
                }
                if (job.TryMakePreToilReservations(pawn, errorOnFailed: true))
                {
                    jobs.jobQueue.EnqueueFirst(job, tag);
                    return true;
                }
                Log.Warning($"TryMakePreToilReservations() returned false right after TryTakeOrderedJob(). This should have been checked before. pawn = {pawn}, job = {job.ToStringSafe()}");
                pawn.ClearReservationsForJob(job);
                return false;
            }
            if (job.TryMakePreToilReservations(pawn, errorOnFailed: true))
            {
                jobs.jobQueue.EnqueueLast(job, tag);
                return true;
            }
            Log.Warning($"TryMakePreToilReservations() returned false right after TryTakeOrderedJob(). This should have been checked before. pawn = {pawn}, job = {job.ToStringSafe()}");
            pawn.ClearReservationsForJob(job);
            return false;
        }
    }
}
