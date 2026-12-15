"""Prepare a fresh Tuanjie export for DevEco and check an NLPP client HAP."""
import argparse
import io
import json
from pathlib import Path
import shutil
import zipfile


# Use the exact artwork configured by LovePlusDemoBuilder for Android/iOS.
ICON = Path(__file__).resolve().parents[2] / "unity-assets/bootstrap/AppIcon/NewLovePlusAppIcon.png"
ICON_FILES = {
    "app_icon": "AppScope/resources/base/media/app_icon.png",
    "icon": "entry/src/main/resources/base/media/icon.png",
    "start_icon": "AppScope/resources/base/media/start_icon.png",
}


SIGNING_SUFFIXES = (".p12", ".p7b", ".p7s", ".jks", ".key", ".cer", ".csr", ".pfx", ".pem",
                    ".dpapi", ".keystore")


def private_files(_directory, names):
    return {name for name in names if name.lower() in (".sign", "local.properties", ".env")
            or name.lower().endswith(SIGNING_SUFFIXES) or name.lower().startswith(".env.")}


def check_icon_refs(app, module):
    ability = next(a for a in module["abilities"] if a["name"] == module["mainElement"])
    refs = (app.get("icon"), ability.get("icon"), ability.get("startWindowIcon"))
    if refs != ("$media:app_icon", "$media:icon", "$media:start_icon"):
        raise ValueError("Unexpected launcher or start icon references in the engine manifest")


def install_icons(project: Path):
    app = json.loads((project / "AppScope/app.json5").read_text("utf-8-sig"))["app"]
    module = json.loads((project / "entry/src/main/module.json5").read_text("utf-8-sig"))["module"]
    check_icon_refs(app, module)
    for name in ICON_FILES.values():
        if not (project / name).is_file():
            raise ValueError(f"Missing engine icon: {name}")
    for name in ICON_FILES.values():
        shutil.copyfile(ICON, project / name)


def matches_launcher_icon(data, source):
    # DevEco may downsample launcher resources to 512 px and re-encode
    # RGB as RGBA. Compare all four channels, including transparency.
    if not data.startswith(b"\x89PNG\r\n\x1a\n"):
        return False
    from PIL import Image, ImageChops, ImageStat

    with Image.open(io.BytesIO(data)) as actual, Image.open(io.BytesIO(source)) as original:
        if actual.size != (512, 512):
            return False
        reference = original.convert("RGBA").resize(actual.size, Image.Resampling.LANCZOS)
        delta = ImageChops.difference(actual.convert("RGBA"), reference)
        return max(ImageStat.Stat(delta).rms) <= 3.0


def check_icons(archive, app, module):
    check_icon_refs(app, module)
    expected = ICON.read_bytes()
    for name in ICON_FILES:
        data = archive.read(f"resources/base/media/{name}.png")
        if data == expected:
            continue
        if name != "start_icon" and matches_launcher_icon(data, expected):
            continue
        raise ValueError(f"Packaged {name} does not match the Android application icon")


def prepare(export: Path, output: Path, sdk: str):
    export = export.resolve(strict=True)
    output = output.resolve()
    if output.exists() or export in output.parents:
        raise ValueError("Choose a new directory outside the export to keep signing settings intact.")
    if not output.is_relative_to(Path("Builds/OpenHarmony").resolve()):
        raise ValueError("Run from the repository root and select an output under Builds/OpenHarmony.")
    profile = json.loads((export / "build-profile.json5").read_text("utf-8-sig"))
    if profile["app"].get("signingConfigs") or (export / ".hvigor").exists():
        raise ValueError("Select the fresh engine export before signing or running Hvigor.")
    product = next(p for p in profile["app"]["products"] if p["name"] == "default")
    product.update(compileSdkVersion=sdk, compatibleSdkVersion="6.0.0(20)", runtimeOS="HarmonyOS")
    product.pop("signingConfig", None)
    packages = json.loads((export / "oh-package.json5").read_text("utf-8-sig"))
    # The exported player does not use the generated ArkTS test harness.
    for name in ("@ohos/hypium", "@ohos/hamock"):
        packages.get("devDependencies", {}).pop(name, None)
    if not packages.get("devDependencies"):
        packages.pop("devDependencies", None)
    for path, marker in (
        ("entry/src/main/ets/ability/TuanjiePlayerAbility.ets", "this.nlppHost.attach("),
        ("entry/src/main/ets/ability/LovePlusHost.ets", "getLiveCreaseRegion("),
    ):
        if marker not in (export / path).read_text("utf-8-sig"):
            raise ValueError(f"Incomplete fold integration in {path}")
    if not (export / "tuanjieLib/libs/arm64-v8a/libloveplus_vorbis.so").is_file():
        raise ValueError("Missing ARM64 Vorbis plugin")
    shutil.copytree(export, output, ignore=private_files)
    for name, obj in (("build-profile.json5", profile), ("oh-package.json5", packages)):
        (output / name).write_text(json.dumps(obj, indent=2) + "\n", encoding="utf-8")
    # Keep the native app distinguishable from an Android installation on the same phone.
    for folder in ("AppScope/resources", "entry/src/main/resources"):
        for path in (output / folder).rglob("string.json"):
            data = json.loads(path.read_text("utf-8-sig"))
            for entry in data["string"]:
                if entry["name"] in ("app_name", "EntryAbility_label") and entry["value"] == "NLPP":
                    entry["value"] = "NLPP Harmony" if "en_US" in path.parts else "NLPP 鸿蒙版"
            path.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    install_icons(output)
    # Let DevEco use its own SDK instead of Tuanjie's standalone tools.
    (output / "local.properties").write_text("", encoding="utf-8")


def check_material_contract(archive):
    # TextAsset.bytes participates in the runtime material archive hash. On
    # Windows a CRLF checkout can compile successfully and fail only at startup.
    root = Path(__file__).resolve().parents[2]
    contract = root / "unity-assets/bootstrap/LovePlusDemo/NativeMaterialState.json"
    expected = contract.read_bytes().replace(b"\r\n", b"\n")
    if not expected:
        raise ValueError("Empty material contract in bootstrap assets")
    with archive.open("resources/rawfile/Data/resources.assets") as stream:
        tail = b""
        while chunk := stream.read(8 * 1024 * 1024):
            data = tail + chunk
            if expected in data:
                return
            tail = data[-len(expected):]
    raise ValueError("Material contract differs from the LF bootstrap file. Re-export the player.")


def verify(hap: Path, bundle: str):
    with zipfile.ZipFile(hap) as z:
        bad = z.testzip()
        if bad:
            raise ValueError(f"Invalid CRC in {bad}")
        manifest = json.loads(z.read("module.json"))
        app, module = manifest["app"], manifest["module"]
        if app["bundleName"] != bundle or "phone" not in module["deviceTypes"]:
            raise ValueError("Wrong application ID or device type")
        check_icons(z, app, module)
        check_material_contract(z)
        for name in ("libil2cpp.so", "libtuanjie.so", "libloveplus_vorbis.so"):
            with z.open("libs/arm64-v8a/" + name) as stream:
                header = stream.read(20)
            if header[:6] != b"\x7fELF\x02\x01" or header[18:20] != b"\xb7\x00":
                raise ValueError(f"Not an AArch64 ELF library: {name}")
        for path in ("ets/modules.abc", "resources/rawfile/Data/level0",
                     "resources/rawfile/Data/Managed/Metadata/global-metadata.dat"):
            if not z.getinfo(path).file_size:
                raise ValueError(f"Empty client component: {path}")
        if any(n.lower().endswith((".lpk", ".lpcontent", ".3ds", ".cci", ".cia") + SIGNING_SUFFIXES)
               or ".sign" in n.lower().split("/") for n in z.namelist()):
            raise ValueError("Unexpected content archive or signing file in the client")
        print(f"{bundle} {app['versionName']} ARM64 client structure, icons and CRC OK (signature unchecked)")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    stage = commands.add_parser("prepare")
    stage.add_argument("export", type=Path)
    stage.add_argument("output", type=Path)
    stage.add_argument("--sdk", default="26.0.1")
    check = commands.add_parser("verify")
    check.add_argument("hap", type=Path)
    check.add_argument("--bundle", default="org.example.nlppmobile")
    args = parser.parse_args()
    if args.action == "prepare":
        prepare(args.export, args.output, args.sdk)
    else:
        verify(args.hap, args.bundle)
