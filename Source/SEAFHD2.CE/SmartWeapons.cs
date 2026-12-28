using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;

namespace SEAFHD2.CE
{

    public static class SmartTargeting
    {
        public static bool Eligible(Thing target, Pawn shooter, Map map)
        {
            if (target == null || target.Destroyed || !target.Spawned || target.Map != map ||
                shooter == null || !target.HostileTo(shooter)) return false;
            if (target is Pawn pawn)
            {
                if (pawn.Dead || pawn.Downed) return false;
            }
            else if (target is Building_Turret turret)
            {
                // Native turrets and CE turrets expose Active at different levels.
                // Respect it when present, then explicitly check ordinary power/fuel controls.
                PropertyInfo active = AccessTools.Property(turret.GetType(), "Active");
                if (active != null && active.PropertyType == typeof(bool) && !(bool)active.GetValue(turret, null)) return false;
                if (turret.TryGetComp<CompPowerTrader>()?.PowerOn == false ||
                    turret.TryGetComp<CompFlickable>()?.SwitchIsOn == false ||
                    turret.TryGetComp<CompBreakdownable>()?.BrokenDown == true ||
                    turret.TryGetComp<CompRefuelable>()?.HasFuel == false) return false;
            }
            else return false;
            foreach (IntVec3 cell in target.OccupiedRect())
                if (!cell.InBounds(map) || cell.Fogged(map)) return false;
            return true;
        }
        public static bool ProjectileSight(ProjectileCE projectile, Thing target)
        {
            Map map = projectile.Map;
            IntVec3 from = projectile.ExactPosition.ToIntVec3();
            if (map == null || target == null || target.Destroyed || !target.Spawned || target.Map != map ||
                !from.InBounds(map) || from.AnyGas(map, GasType.BlindSmoke)) return false;
            foreach (IntVec3 cell in target.OccupiedRect())
                if (!cell.InBounds(map) || cell.Fogged(map)) return false;
            if (target is Pawn pawn && (pawn.Dead || pawn.Downed)) return false;
            return GenSight.LineOfSight(from, target.Position, map, CellRect.SingleCell(from), target.OccupiedRect(),
                cell => !cell.AnyGas(map, GasType.BlindSmoke));
        }
    }
}
