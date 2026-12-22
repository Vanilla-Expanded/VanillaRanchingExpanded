using RimWorld;
using System;
using System.Collections.Generic;
using System.Text;
using Verse;
using Verse.AI;

namespace VanillaRanchingExpanded
{
    public class Building_AnimalTrough : Building_Storage
    {
        public float nutritionTarget = 6f;
        [NonSerialized] public bool draggingNutritionBar;
        private readonly AnimalTroughRefillBatch batch = new AnimalTroughRefillBatch();

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref nutritionTarget, "nutritionTarget", 6f);
            Scribe_Values.Look(ref batch.remainingNutrition, "refillNutritionRemaining", 0f);
            Scribe_Values.Look(ref batch.started, "refillBatchStarted", false);
            Scribe_Values.Look(ref batch.manual, "manualRefillBatch", false);
            Scribe_Values.Look(ref batch.lastProgressTick, "lastRefillProgressTick", -1);
            Scribe_Values.Look(ref batch.nextCheckTick, "nextRefillCheckTick", -1);
        }


        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
            if (batch.nextCheckTick < 0) { batch.nextCheckTick = Find.TickManager.TicksGame + (int)((uint)thingIDNumber * 391u % AnimalTroughRefillBatch.CheckInterval); }
            if (batch.Active && batch.lastProgressTick < 0) batch.lastProgressTick = Find.TickManager.TicksGame;

        }

        public void SetNutritionTarget(float value)
        {
            value = Math.Clamp(value, 0f, 100f);
            if (storageGroup == null) { ApplyNutritionTarget(value); }

            else { 
                foreach (IStorageGroupMember member in storageGroup.members) { 
                    if (member is Building_AnimalTrough trough) { 
                        trough.ApplyNutritionTarget(value); 
                    } 
                } 
            }
        }

        private void ApplyNutritionTarget(float value)
        {
            nutritionTarget = value;
            if (Spawned) { 
                batch.ClampToSpace(value - GetStoredNutrition(), Find.TickManager.TicksGame);
            }
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos())
                yield return gizmo;
            yield return new Gizmo_AnimalTroughNutrition(this);
        }

        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (FloatMenuOption option in base.GetFloatMenuOptions(selPawn))
                yield return option;
            if (!selPawn.IsColonistPlayerControlled || selPawn.Drafted || selPawn.Faction != Faction) yield break;

            if (selPawn.WorkTypeIsDisabled(WorkTypeDefOf.Hauling) ||
                !selPawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))
            {
                yield return new FloatMenuOption("VRE_CannotHaulTrough".Translate(), null);
                yield break;
            }
            if (TryMakeRefillJob(selPawn, true) == null)
            {
                yield return new FloatMenuOption("VRE_CannotRefillTrough".Translate(), null);
                yield break;
            }
            yield return new FloatMenuOption("VRE_RefillTrough".Translate(), () =>
            {
                Job job = TryMakeRefillJob(selPawn, true);
                if (job != null) selPawn.jobs.TryTakeOrderedJob(job);
            });
        }

        public override string GetInspectString()
        {
            var text = new StringBuilder(base.GetInspectString());
            if (Spawned)
            {
                if (text.Length > 0) text.AppendLine();
                text.Append("VRE_TroughNutrition".Translate(GetStoredNutrition().ToString("0.##"),
                    nutritionTarget.ToString("0.##")));
                if (nutritionTarget <= 0f)
                    text.AppendLine().Append("VRE_TroughDisabled".Translate());
                else if (batch.Active)
                    text.AppendLine().Append("VRE_TroughRefilling".Translate(batch.remainingNutrition.ToString("0.##")));
            }
            return text.ToString();
        }

        public override void TickRare()
        {
            base.TickRare();
            if (!Spawned) return;
            int now = Find.TickManager.TicksGame;
            batch.ClampToSpace(nutritionTarget - GetStoredNutrition(), now);
            if (Faction != Faction.OfPlayer || this.IsForbidden(Faction.OfPlayer))
            {
                if (batch.Active) batch.Complete(now);
                return;
            }
            if (batch.Active)
            {
                if ((!batch.manual && !HasAnimalsToFeed(GetEnclosedPen())) || batch.IsStalled(now, HasRefillJob()))
                    batch.Complete(now);
                return;
            }
            if (now < batch.nextCheckTick) return;
            batch.nextCheckTick = now + AnimalTroughRefillBatch.CheckInterval;
            if (nutritionTarget <= 0f) return;

            CompAnimalPenMarker marker = GetEnclosedPen();
            if (HasAnimalsToFeed(marker) && PenNeedsFood(marker) && HasRefillSource(nutritionTarget - GetStoredNutrition()))
            {
                batch.Approve(nutritionTarget - GetStoredNutrition(), now);
            }
                
        }

        internal bool TryStartRefill(bool forced)
        {
            if (forced)
            {
                if (!Spawned || nutritionTarget <= GetStoredNutrition()) return false;
                batch.Approve(nutritionTarget - GetStoredNutrition(), Find.TickManager.TicksGame, true);
            }
            if (!CanContinueRefill()) return false;
            if (!batch.started && !batch.manual)
            {
                if (!PenNeedsFood(GetEnclosedPen()))
                {
                    batch.Complete(Find.TickManager.TicksGame);
                    return false;
                }
            }
            batch.started = true;
            batch.lastProgressTick = Find.TickManager.TicksGame;
            return true;
        }

        internal bool CanContinueRefill()
        {
            if (!Spawned || nutritionTarget <= 0f || !batch.Active || this.IsForbidden(Faction.OfPlayer)) return false;
            return batch.manual || HasAnimalsToFeed(GetEnclosedPen());
        }

        private bool PenNeedsFood(CompAnimalPenMarker marker)
        {
            if (marker == null) return false;
            List<Pawn> animals = GetPenAnimals(marker);
            var demand = new float[animals.Count];
            for (int i = 0; i < animals.Count; i++)
                demand[i] = SimplifiedPastureNutritionSimulator.NutritionConsumedPerDay(animals[i]);
            var budget = new AnimalTroughNutritionBudget(demand);
            var edible = new bool[animals.Count];
            var deliveries = GetPendingDeliveries(marker);
            var reserved = new Dictionary<Thing, int>();
            foreach (var delivery in deliveries)
            {
                if (!delivery.food.Spawned) continue;
                reserved.TryGetValue(delivery.food, out int count);
                reserved[delivery.food] = count + delivery.count;
            }
            foreach (Thing food in Map.listerThings.AllThings)
            {
                if (!budget.NeedsFood) return false;
                if (!food.IngestibleNow || (food.def.category != ThingCategory.Item && !(food is Plant))) continue;
                Region region = Map.regionGrid.GetValidRegionAt(food.Position);
                if (region == null || !marker.PenState.ContainsConnectedRegion(region)) continue;
                reserved.TryGetValue(food, out int count);
                float amount = food.GetStatValue(StatDefOf.Nutrition) *
                    (food is Plant plant ? plant.Growth : Math.Max(0, food.stackCount - count));
                AddFoodToBudget(budget, animals, edible, food, food.Position, amount);
            }
            foreach (var delivery in deliveries)
                AddFoodToBudget(budget, animals, edible, delivery.food, delivery.cell,
                    delivery.count * delivery.food.GetStatValue(StatDefOf.Nutrition));
            return budget.NeedsFood;
        }

        private static void AddFoodToBudget(AnimalTroughNutritionBudget budget, List<Pawn> animals, bool[] edible,
            Thing food, IntVec3 cell, float nutrition)
        {
            for (int i = 0; i < animals.Count; i++)
            {
                Pawn animal = animals[i];
                edible[i] = animal.RaceProps.CanEverEat(food.def) && !food.IsForbidden(animal.Faction) &&
                    !cell.IsForbidden(animal) && animal.CanReach(cell, PathEndMode.Touch, animal.NormalMaxDanger());
            }
            budget.AddFood(nutrition, edible);
        }

        private static bool HasAnimalsToFeed(CompAnimalPenMarker marker)
        {
            return marker != null && marker.PenFoodCalculator.SumNutritionConsumptionPerDay > 0f;
        }

        private bool HasRefillJob()
        {
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                if (pawn.CurJob?.def == InternalDefOf.VRE_RefillAnimalTrough && AllSlotCellsList().Contains(pawn.CurJob.GetTarget(TargetIndex.B).Cell))
                {
                    return true;
                }                  
            }               
            return false;
        }

        internal Job TryMakeRefillJob(Pawn pawn, bool forced)
        {
            if (!Spawned || pawn.Map != Map || nutritionTarget <= 0f || Faction != pawn.Faction || this.IsForbidden(pawn) || !pawn.CanReserve(this) || HasRefillJob()) return null;
            if (!forced && (!batch.Active || (!batch.manual && !HasAnimalsToFeed(GetEnclosedPen())))) return null;

            float remaining = forced ? nutritionTarget - GetStoredNutrition() :
                Math.Min(batch.remainingNutrition, nutritionTarget - GetStoredNutrition());
            Thing bestFood = null;
            IntVec3 bestCell = IntVec3.Invalid;
            int bestCount = 0;
            float bestNutrition = 0f;
            float bestDistance = float.MaxValue;

            foreach (Thing food in Map.listerThings.AllThings)
            {
                if (!IsRefillFood(food)) continue;
                float perItem = food.GetStatValue(StatDefOf.Nutrition);
                int fittingCount = AnimalTroughRefillBatch.CountThatFits(remaining, perItem);
                if (fittingCount <= 0 || !HasPhysicalSpace(food)) continue;
                if (!HaulAIUtility.PawnCanAutomaticallyHaul(pawn, food, forced)) continue;
                if (pawn.carryTracker.CarriedThing != null && !pawn.carryTracker.CarriedThing.CanStackWith(food)) continue;
                int count = Math.Min(fittingCount, Math.Min(food.stackCount, pawn.carryTracker.AvailableStackSpace(food.def)));
                if (count <= 0 || !TryFindRefillCell(pawn, food, out IntVec3 cell, out int space)) continue;
                count = Math.Min(count, space);
                float deliveredNutrition = count * perItem;
                float distance = pawn.Position.DistanceToSquared(food.Position) + food.Position.DistanceToSquared(cell);
                if (AnimalTroughRefillBatch.IsBetterDelivery(deliveredNutrition, distance, bestNutrition, bestDistance))
                {
                    bestFood = food;
                    bestCell = cell;
                    bestCount = count;
                    bestNutrition = deliveredNutrition;
                    bestDistance = distance;
                }
            }

            if (bestFood == null)
            {
                return null;
            }
            Job job = JobMaker.MakeJob(InternalDefOf.VRE_RefillAnimalTrough, bestFood, bestCell);
            job.count = bestCount;
            job.haulMode = HaulMode.ToCellStorage;
            job.haulOpportunisticDuplicates = false;
            return job;
        }

        private bool IsRefillFood(Thing food)
        {
            return food.Spawned && food.def.category == ThingCategory.Item && food.IngestibleNow && GetParentStoreSettings().AllowedToAccept(food) && Accepts(food) &&
            !(Map.haulDestinationManager.SlotGroupParentAt(food.Position) is Building_AnimalTrough);
        }

        private bool HasRefillSource(float remaining)
        {
            foreach (Thing food in Map.listerThings.AllThings)
            {
                if (IsRefillFood(food) && HasPhysicalSpace(food) && AnimalTroughRefillBatch.CountThatFits(remaining, food.GetStatValue(StatDefOf.Nutrition)) > 0)
                    return true;
            }              
            return false;
        }

        private bool HasPhysicalSpace(Thing food)
        {
            foreach (IntVec3 cell in AllSlotCellsList())
            {
                if (CellSpaceFor(cell, food) > 0) return true;
            }               
            return false;
        }

        internal bool TryFindRefillCell(Pawn pawn, Thing food, out IntVec3 cell, out int space)
        {
            cell = IntVec3.Invalid;
            space = 0;
            foreach (IntVec3 candidate in AllSlotCellsList())
            {
                int candidateSpace = CellSpaceFor(candidate, food);
                if (candidateSpace <= space || candidate.IsForbidden(pawn) || !pawn.CanReach(candidate, PathEndMode.Touch, pawn.NormalMaxDanger()) || !pawn.CanReserve(candidate)) continue;
                cell = candidate;
                space = candidateSpace;
            }
            return cell.IsValid;
        }

        internal int CellSpaceFor(IntVec3 cell, Thing food)
        {
            if (!Spawned || Map.haulDestinationManager.SlotGroupParentAt(cell) != this || !cell.IsValidStorageFor(Map, food) || cell.ContainsStaticFire(Map)) return 0;
            int stacks = 0;
            int space = 0;
            foreach (Thing item in cell.GetThingList(Map))
            {
                if (item.def.category != ThingCategory.Item) continue;
                stacks++;
                if (item.CanStackWith(food)) space += Math.Max(0, item.def.stackLimit - item.stackCount);
            }

            if (stacks < def.building.maxItemsInCell) space += food.def.stackLimit;
            return space;
        }

        internal int DeliveryCount(Thing food, IntVec3 cell)
        {
            if (!CanContinueRefill() || !Accepts(food) || !GetParentStoreSettings().AllowedToAccept(food)) return 0;
            return Math.Min(food.stackCount, Math.Min(CellSpaceFor(cell, food), AnimalTroughRefillBatch.CountThatFits(Math.Min(batch.remainingNutrition,
            nutritionTarget - GetStoredNutrition()), food.GetStatValue(StatDefOf.Nutrition))));
        }

        internal void Notify_Delivered(float nutrition)
        {
            batch.Delivered(nutrition, Find.TickManager.TicksGame);
        }

        private List<(Thing food, int count, IntVec3 cell)> GetPendingDeliveries(CompAnimalPenMarker marker)
        {
            var deliveries = new List<(Thing food, int count, IntVec3 cell)>();
            var reserved = new Dictionary<Thing, int>();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                Job job = pawn.CurJob;
                if (job?.def != InternalDefOf.VRE_RefillAnimalTrough || pawn.Downed) continue;
                IntVec3 cell = job.GetTarget(TargetIndex.B).Cell;
                if (!cell.InBounds(Map)) continue;
                if (!(Map.haulDestinationManager.SlotGroupParentAt(cell) is Building_AnimalTrough other) ||
                    other == this || !other.CanContinueRefill() || other.IsForbidden(pawn) ||
                    other.GetEnclosedPen()?.PenState != marker.PenState ||
                    !pawn.CanReach(cell, PathEndMode.Touch, pawn.NormalMaxDanger())) continue;
                Thing food = pawn.carryTracker.CarriedThing ?? job.GetTarget(TargetIndex.A).Thing;
                if (food == null || !food.IngestibleNow) continue;
                reserved.TryGetValue(food, out int assigned);
                int count = Math.Min(job.count, Math.Min(Math.Max(0, food.stackCount - assigned), other.DeliveryCount(food, cell)));
                if (count <= 0) continue;
                reserved[food] = assigned + count;
                deliveries.Add((food, count, cell));
            }
            return deliveries;
        }

        private List<Pawn> GetPenAnimals(CompAnimalPenMarker marker)
        {
            var animals = new List<Pawn>();
            foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned)
            {
                Region region = Map.regionGrid.GetValidRegionAt(pawn.Position);
                if (MapPlantGrowthRateCalculator.IsPastureAnimal(pawn.def) && region != null && marker.PenState.ContainsConnectedRegion(region))
                {
                    animals.Add(pawn);
                }                
            }
            return animals;
        }

        public float GetStoredNutrition()
        {
            float nutrition = 0f;
            foreach (Thing food in slotGroup.HeldThings)
            {
                nutrition += food.GetStatValue(StatDefOf.Nutrition) * food.stackCount;
            }              
            return nutrition;
        }

        private CompAnimalPenMarker GetEnclosedPen()
        {
            if (!Spawned) return null;
            Region region = Map.regionGrid.GetValidRegionAt(Position);
            if (region == null) return null;
            foreach (Building building in Map.listerBuildings.allBuildingsAnimalPenMarkers)
            {
                CompAnimalPenMarker marker = building.GetComp<CompAnimalPenMarker>();
                if (marker?.PenState != null && marker.PenState.Enclosed && marker.PenState.ContainsConnectedRegion(region)) return marker;
            }
            return null;
        }
    }
}
