using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using RimWorld;
using SEAFHD2.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;

namespace SEAFHD2.CE
{
    public static class FullOrdnanceLaunchContext { [ThreadStatic] public static float Range; }
}
