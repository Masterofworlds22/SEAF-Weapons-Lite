"""Build SEAF Weapons Lite against local RimWorld 1.7 references. No game launch or install."""
import argparse
import hashlib
import json
import os
from pathlib import Path, PureWindowsPath
import shutil
import subprocess
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parent
OUT = ROOT / "out"
PLAN = json.loads((ROOT / "Build" / "manifest.json").read_bytes())
TARGETS = {
    "Core": "Common/Assemblies/SEAFHD2.Core.dll",
    "Vanilla": "Vanilla/Assemblies/SEAFHD2.CE.dll",
    "CE": "CE/Assemblies/SEAFHD2.CE.dll",
}


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def local_file(var, name=""):
    value = os.getenv(var)
    require(value, f"Set {var} as described in README.md.")
    file = (Path(value).expanduser() / name).resolve()
    require(file.is_file(), f"Check {var}. Missing {name or 'assembly'}.")
    return file


def compiler(verify):
    require(shutil.which("dotnet"), "Install a .NET SDK and put dotnet on PATH.")
    choices = []
    for row in subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines():
        version, sep, directory = row.partition(" [")
        major = version.split(".")[0]
        if sep and major.isdigit() and int(major) >= 6:
            csc = Path(directory.rstrip("]")) / version / "Roslyn" / "bincore" / "csc.dll"
            if csc.is_file():
                choices.append((version, csc))
    require(choices, "A .NET SDK with C# 10 support is required.")
    for version, csc in choices:
        if version == PLAN["sdk"]:
            return csc
    require(not verify, f"Verification requires .NET SDK {PLAN['sdk']}.")
    print(f"Using alternate SDK {choices[-1][0]} for development.")
    return choices[-1][1]


def references(with_ce, verify):
    version = local_file("RIMWORLD17", "Version.txt")
    game = version.read_text(encoding="utf-8-sig").strip()
    require(game.startswith("1.7."), "RIMWORLD17 must point at a RimWorld 1.7 installation.")
    require(not verify or game == PLAN["game"], f"Expected RimWorld {PLAN['game']}.")
    names = {"mscorlib", "netstandard", "Assembly-CSharp", "UnityStubs",
             "Waylith", "Waylith.UnityCompat", "Microsoft.CSharp"}
    game_libs = sorted(
        (p for p in version.parent.glob("*.dll") if not p.name.endswith(".Native.dll")
         and (p.stem in names or p.name.startswith(("Brutal.Core.", "System.")))),
        key=PureWindowsPath,
    )
    require(names.issubset(p.stem for p in game_libs), "Missing RimWorld runtime assemblies.")
    harmony = local_file("HARMONY17")
    ce = local_file("CE17", "Assemblies/CombatExtended.dll") if with_ce else None
    if verify:
        deps = {"Assembly-CSharp.dll": version.parent / "Assembly-CSharp.dll",
                "UnityStubs.dll": version.parent / "UnityStubs.dll", "0Harmony.dll": harmony}
        if ce:
            deps["CombatExtended.dll"] = ce
        for name, file in deps.items():
            require(digest(file) == PLAN["references"][name], f"Reference mismatch for {name}.")
    return game_libs + [harmony], ce


def validate_inputs(verify):
    # Use the explicit compiler lists. Combining both adapters with a glob breaks save compatibility.
    files = {p.relative_to(ROOT).as_posix(): p for tree, glob in (("Source", "*.cs"), ("Mod", "*.xml"))
             for p in (ROOT / tree).rglob(glob)}
    roster = set()
    for backend in TARGETS:
        group = PLAN["sources"][backend]
        require(len(group) == len(set(group)), f"Duplicate source in {backend}.")
        roster.update(group)
    require(roster == {n for n in files if n.endswith(".cs")}, "Update the C# lists in Build/manifest.json.")
    for name, path in files.items():
        if name.endswith(".xml"):
            ET.parse(path)
    if verify:
        require(files.keys() == PLAN["files"].keys(), "Source or XML inventory has changed.")
        for name, file in files.items():
            require(digest(file) == PLAN["files"][name], f"Package input changed: {name}")
        meta = ET.parse(files["Mod/About/About.xml"])
        require(meta.findtext("packageId") == PLAN["packageId"] and
                meta.findtext("modVersion") == PLAN["modVersion"], "Unexpected mod metadata.")
        print("Source and XML match the recorded package.")
    return files


def core_sources(paths, stage):
    # The release builder generates this input before sorting. Cooling-only weapons
    # have no physical heat sink. A null definition name would break the lookup.
    original = ROOT / "Source/SEAFHD2.Core/ThermalWeapon.cs"
    anchor = "ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail(Props.sinkDefName);"
    guard = "if (string.IsNullOrEmpty(Props.sinkDefName)) return null;"
    body = original.read_text(encoding="utf-8-sig")
    require(body.count(anchor) == 1 and guard not in body, "Review the thermal source transformation.")
    generated = stage / original.name
    generated.write_text(body.replace(anchor, guard + "\n            " + anchor),
                         encoding="utf-8", newline="\r\n")
    # Generated/ThermalWeapon.cs preceded Version.cs in the verified build.
    return [generated] + [p for p in paths if p != original]


def compile_target(kind, csc, stage, libraries):
    paths = [ROOT / rel for rel in PLAN["sources"][kind]]
    if kind == "Core":
        paths = core_sources(paths, stage)
    target = stage / TARGETS[kind]
    target.parent.mkdir(parents=True)
    args = [
        "-nostdlib+", "-nologo", "-target:library", "-langversion:10",
        "-parallel-", "-optimize+", "-deterministic+", "-define:RIMWORLD_1_7",
        f'-pathmap:"{ROOT}=/Lite"', f'-out:"{target}"',
    ]
    if kind == "CE":
        args.append("-define:LITE_CE")
    args.extend(f'-r:"{p}"' for p in libraries)
    args.extend(f'"{p}"' for p in paths)
    # Long Steam paths can exceed the Windows command line limit. Keep all paths temporary.
    rsp = stage / (kind + ".rsp")
    rsp.write_text("\n".join(args) + "\n", encoding="utf-8")
    print(f"Compiling {kind} from {len(paths)} inputs", flush=True)
    result = subprocess.run(["dotnet", str(csc), "-noconfig", "@" + str(rsp)], cwd=ROOT)
    require(result.returncode == 0, f"Failed to compile {kind}.")
    return target


def compare(package, files, outputs):
    require(package.is_file() and digest(package) == PLAN["playerSha256"],
            "Use the exact player ZIP for this version.")
    xml = {n[4:]: p for n, p in files.items() if n.startswith("Mod/")}
    checks = {**xml, **outputs}
    with ZipFile(package) as archive:
        names = archive.namelist()
        require(len(set(names)) == len(names), "Package has duplicate file names.")
        require({n for n in names if n.endswith(".xml")} == xml.keys(), "XML list differs.")
        for name, path in checks.items():
            require(archive.read(name) == path.read_bytes(), f"Player ZIP differs at {name}.")
    print(f"Player ZIP matches all {len(xml)} XML files and {len(outputs)} selected DLLs byte for byte.")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--backend", type=str.lower, choices=("vanilla", "ce", "both"), default="both")
    parser.add_argument("--verify", action="store_true", help="Require the pinned toolchain, inputs and DLL hashes.")
    parser.add_argument("--compare-package", type=Path, metavar="PLAYER_ZIP",
                        help="Also compare the XML and selected DLLs with the exact local player archive.")
    args = parser.parse_args()
    verify = args.verify or args.compare_package is not None
    print(f"SEAF Weapons Lite {PLAN['version']}")
    os.environ.setdefault("DOTNET_PROCESSOR_COUNT", "2")
    files = validate_inputs(verify)
    libraries, ce = references(args.backend != "vanilla", verify)
    csc = compiler(verify)
    require(not verify or digest(csc) == PLAN["compilerSha256"], "Unexpected Roslyn compiler.")
    require(OUT.resolve() == OUT, "Refusing a redirected output folder.")
    OUT.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="compile-", dir=OUT) as tmp:
        stage = Path(tmp)
        core = compile_target("Core", csc, stage, libraries)
        outputs = {TARGETS["Core"]: core}
        if args.backend != "ce":
            outputs[TARGETS["Vanilla"]] = compile_target("Vanilla", csc, stage, libraries + [core])
        if ce:
            outputs[TARGETS["CE"]] = compile_target("CE", csc, stage, libraries + [core, ce])
        for name, file in outputs.items():
            result = digest(file)
            require(not verify or result == PLAN["assemblies"][name], f"Mismatch in {name}: {result}")
            print(f"{result}  {name}")
        if args.compare_package:
            compare(args.compare_package, files, outputs)
        for name in outputs:
            require((OUT / name).resolve() == OUT / name, "Refusing a redirected output.")
        for name, file in outputs.items():
            dest = OUT / name
            dest.parent.mkdir(parents=True, exist_ok=True)
            file.replace(dest)
    print("Verified assemblies in out/." if verify else "Built development assemblies in out/.")


if __name__ == "__main__":
    main()
