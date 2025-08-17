using HarmonyLib;
using RimWorld;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
            ls.IntEntry(ref AutoSwapSettings.duration,ref buffer);
            ls.End();
        }
        public void DoSettingsJobContents(Rect inRect)
        {
            if (refliter)
            {
                jobDefs = DefDatabase<JobDef>.AllDefs.ToList();
                jobDefs.Remove(JobDefOf.Wait_MaintainPosture);
                jobDefs.RemoveAll(a => !qsWidget.filter.Matches(a.reportString));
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
                if (Widgets.RadioButtonLabeled(laRect, jobDefs[i].reportString, has))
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
        private Job job = null;
        internal int boundAreaID = -1;
        internal bool workGetIntoArea = true;
        internal bool workGetOutArea = true;
        internal bool isBoundOurside = true;
        public List<string> boundApparelDefs = new List<string>();
        internal bool startJob = false;
        public List<string> toStandApparelDefs = new List<string>();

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
                        if (area == null)
                        {
                            boundAreaID = -1;
                        }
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

            if (work && pawn != null && pawn.apparel != null && pawn.apparel.WornApparel != null
            && innerJob != null && OutfitStand != null && OutfitStand.HeldItems != null
            && pawn.CanReach(OutfitStand, PathEndMode.Touch, Danger.None)
            && BoundArea != null && !boundApparelDefs.NullOrEmpty())
            {
                bool start = false;
                bool targetInArea = !innerJob.AnyTargetOutsideArea(BoundArea);
                List<string> pawnApparel = pawn.apparel.WornApparel.Select(x => x.def.defName).ToList();
                List<string> heldItem = OutfitStand.HeldItems.Where(x => x is Apparel).Select(x => x.def.defName).ToList();
                List<string> boundApparel = new List<string>(boundApparelDefs);
                bool notNull = pawnApparel != null;
                if (workGetOutArea && !targetInArea && notNull)
                {

                    start = isBoundOurside ? OutsideGetJob(heldItem, pawnApparel, boundApparel) : InsideGetJob(heldItem, pawnApparel, boundApparel);
                }
                else if (workGetIntoArea && targetInArea && notNull)
                {
                    start = isBoundOurside ? InsideGetJob(heldItem, pawnApparel, boundApparel) : OutsideGetJob(heldItem, pawnApparel, boundApparel);
                }
                if (start)
                {
                    job = JobMaker.MakeJob(JobDefOf.UseOutfitStand, OutfitStand);
                }
                else
                {
                    job = null;
                }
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
        private bool OutsideGetJob(List<string> heldItem, List<string> pawnApparel, List<string> boundApparel)
        {
            if (!heldItem.NullOrEmpty())
            {
                bool noApparel = pawnApparel.Count == 0;
                boundApparel.RemoveAll(a => !noApparel && pawnApparel.Contains(a));
                if ((noApparel || !boundApparel.NullOrEmpty()) && heldItem.Intersect(boundApparel).Any())
                {
                    return true;
                }
            }
            return false;
        }

        private bool InsideGetJob(List<string> heldItem, List<string> pawnApparel, List<string> boundApparel)
        {
            bool hasApparel = pawnApparel.Count > 0;
            if (hasApparel)
            {
                bool empty = heldItem.Count == 0;
                var boundApparel1 = boundApparel.Where(a => pawnApparel.Contains(a) && (empty || !heldItem.Contains(a)));

                if (boundApparel1.Any())
                {
                    toStandApparelDefs = boundApparel1.ToList();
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
            Scribe_Values.Look(ref boundAreaID, "boundAreaID", -1);
            Scribe_Collections.Look(ref boundApparelDefs, "boundApparelDefs", LookMode.Value);
            if (boundApparelDefs == null)
            {
                boundApparelDefs = new List<string>();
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
                    //Log.Warning("Swap!");
                    //work = true;
                    if (OutfitStand != null)
                    {
                        var list = OutfitStand.HeldItems.Where(x => x is Apparel).Select(x => x as Apparel).ToList();
                        Find.WindowStack.Add(new AutoSwapCompWindows(this, list));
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
        public override Vector2 InitialSize => new Vector2(400f, 800f);
        public AutoSwapCompWindows(AutoSwapComp comp, List<Apparel> apparels)
        {
            this.comp = comp;
            areas = Find.CurrentMap?.areaManager?.AllAreas;
            doCloseButton = true;
            closeOnClickedOutside = true;
            draggable = true;
            doCloseX = true;
            this.apparels = apparels;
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
            //var str = comp.boundApparelDefs.NullOrEmpty() ? " " : string.Join(", ", comp.boundApparelDefs);
            Widgets.DrawHighlightSelected(rect1);
            GUI.Label(rect1, "Bound".Translate() + "Zone".Translate(), GUIStyleMM);
            if (Mouse.IsOver(rect1))
            {
                TooltipHandler.TipRegion(rect1, "BoundZoneDisc".Translate());
            }
            float height = (inRect.height - rect1.y - 90f) / 2 - 40f;
            Rect rect2 = new Rect(inRect.x + 2f, rect1.y + 35f, inRect.width - 4f, height);
            DoWindowScrollArea(rect2);
            rect2.y += height + 5f;
            rect1.y = rect2.y;
            Widgets.DrawHighlightSelected(rect1);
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
            bool b0 = comp.boundApparelDefs.NullOrEmpty();
            if (a0 && b0)
            {
                return;
            }
            List<ThingDef> apparelDefs = new List<ThingDef>();
            if (!a0)
            {
                foreach (var apparel in apparels)
                {
                    apparelDefs.Add(apparel.def);
                }
            }
            if (!b0)
            {
                foreach (var defName in comp.boundApparelDefs)
                {
                    ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                    if (def != null && (apparelDefs.Count == 0 || !apparelDefs.Contains(def)))
                    {
                        apparelDefs.Add(def);
                    }
                }
            }
            if (apparelDefs.NullOrEmpty())
            {
                return;
            }
            Widgets.DrawWindowBackground(inRect.ExpandedBy(2f));
            string r = "Remove".Translate();
            string b = "Bound".Translate();
            var viewRect = new Rect(0, 0, inRect.width - 17, 35f * areas.Count);
            var labLoc = new Rect(35, 0, viewRect.width - 125, 30);
            var iconLoc = new Rect(0, 0, 30, 30);
            var butLoc = new Rect(labLoc.x + labLoc.width, 0, 90, 30);
            Widgets.BeginScrollView(inRect, ref scrollPosition1, viewRect);
            for (int i = 0; i < apparelDefs.Count; i++)
            {
                ThingDef def = apparelDefs[i];
                if (def.uiIcon != null)
                {
                    GUI.DrawTexture(iconLoc, def.uiIcon);
                }
                Widgets.Label(labLoc, def.label);
                bool isSelected = comp.boundApparelDefs.Contains(def.defName);
                string text = isSelected ? r : b;
                if (Widgets.ButtonText(butLoc, text))
                {
                    if (isSelected)
                    {
                        comp.boundApparelDefs.Remove(def.defName);
                    }
                    else
                    {
                        comp.boundApparelDefs.Add(def.defName);
                    }
                }
                labLoc.y += 35;
                iconLoc.y += 35;
                butLoc.y += 35;
            }
            Widgets.EndScrollView();
        }
        public void DoWindowScrollArea(Rect inRect)
        {
            if (areas.NullOrEmpty())
            {
                return;
            }
            Widgets.DrawWindowBackground(inRect.ExpandedBy(2f));
            string r = "Remove".Translate();
            string b = "Bound".Translate();
            var viewRect = new Rect(0, 0, inRect.width - 17, 35f * areas.Count);
            var labLoc = new Rect(35, 0, viewRect.width - 125, 30);
            var iconLoc = new Rect(0, 0, 30, 30);
            var butLoc = new Rect(labLoc.x + labLoc.width, 0, 90, 30);
            Widgets.BeginScrollView(inRect, ref scrollPosition, viewRect);
            for (int i = 0; i < areas.Count; i++)
            {
                Area area = areas[i];
                if (area.ColorTexture != null)
                {
                    GUI.DrawTexture(iconLoc, area.ColorTexture);
                }
                Widgets.Label(labLoc, area.Label);
                bool isSelected = area.ID == comp.boundAreaID;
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
                    }

                }
                labLoc.y += 35;
                iconLoc.y += 35;
                butLoc.y += 35;
            }
            Widgets.EndScrollView();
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
            ResetAutoSwapJob();
            base.TryUnassignPawn(pawn, sort, uninstall);
        }

        public void ResetAutoSwapJob()
        {
            AutoSwapComp comp = parent?.TryGetComp<AutoSwapComp>();
            if (comp != null)
            {
                comp.startJob = false;
            }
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
            ResetAutoSwapJob();
            int max = MaxAssignedPawnsCount < 1 ? 1 : MaxAssignedPawnsCount;
            while (assignedPawns != null && assignedPawns.Count >= max)
            {
                assignedPawns.RemoveAt(assignedPawns.Count - 1);
            }
            base.TryAssignPawn(pawn);
        }
    }

    [StaticConstructorOnStartup]
    public static class HarmonyPatchesAutoSwap
    {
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
            MethodInfo method1 = AccessTools.Method(typeof(JobDriver_UseOutfitStand), nameof(JobDriver_UseOutfitStand.Notify_Starting));
            if (method1 != null)
            {
                harmony.Patch(method1, postfix: new HarmonyMethod(typeof(HarmonyPatchesAutoSwap), nameof(PostfixNotify_Starting)));
            }
        }

        public static void PostfixTryOpportunisticJob(Job finalizerJob, Job job, bool __state, ref Job __result)
        {
            if (__state && finalizerJob != null && __result == null)
            {
                __result = finalizerJob;
            }
        }

        private static void PrefixTryOpportunisticJob(ref Job finalizerJob, Job job, ref bool __state, Pawn_JobTracker __instance, Pawn ___pawn)
        {
            __state = false;
            var list = AutoSwapSettings.eliminateJobs;
            if (finalizerJob != null || job.def == JobDefOf.UseOutfitStand || job.def == JobDefOf.Wait_MaintainPosture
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
                    c.startJob = false;
                    if (preJob == null && c.TryGetJob(pawn, job, out preJob))
                    {
                        c.startJob = true;
                    }
                }
            }
            if (preJob != null)
            {
                finalizerJob = preJob;
                __state = true;
            }
        }

        public static void PostfixNotify_Starting(JobDriver_UseOutfitStand __instance, ref int ___duration, ref HashSet<Apparel> ___wornApparelToTransferToStand)
        {
            var driver = __instance;
            var toStand = ___wornApparelToTransferToStand;
            var thing = driver.job.targetA.Thing;
            if (thing is Building_OutfitStand stand)
            {
                var comp = stand.GetComp<AutoSwapComp>();
                var assign = stand.GetComp<CompAssignableToPawn_AutoSwap>();
                if (comp == null || assign == null || !comp.work || !comp.startJob)
                {
                    return;
                }
                ___duration = AutoSwapSettings.duration>= 0 ? AutoSwapSettings.duration : 0;
                if (comp.toStandApparelDefs.NullOrEmpty())
                {
                    return;
                }
                comp.startJob = false;
                Pawn pawn = driver.pawn;
                if (!assign.AssignedAnything(pawn))
                {
                    return;
                }
                if (pawn.apparel != null && !pawn.apparel.WornApparel.NullOrEmpty())
                {
                    foreach (var app in pawn.apparel.WornApparel)
                    {
                        if (comp.toStandApparelDefs.Contains(app.def.defName))
                        {
                            toStand.Add(app);
                        }
                    }

                }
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
            if (job.def == JobDefOf.UseOutfitStand)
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
                    c.startJob = false;
                    if (preJob == null && c.TryGetJob(pawn, postJob, out preJob))
                    {
                        c.startJob = true;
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
