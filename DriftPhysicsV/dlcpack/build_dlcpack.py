"""Writes DriftPhysicsV's dlcpack: the dash cam's timecycle modifiers, from the game's vanilla modifiers.

usage: build_dlcpack.py <vanilla timecycle folder> [output folder]

The vanilla folder has timecycle_mods_1.xml to timecycle_mods_4.xml, from common/data/timecycle/ in
mods/update/update.rpf:

    python tools/rpf.py extract "<game>/mods/update/update.rpf" <out_dir> timecycle_mods_

Writes dlc.rpf next to this script, for both editions, installed in mods/update/x64/dlcpacks/driftphysicsv/ with
dlcpacks:/driftphysicsv/ in dlclist.xml. Its files are also written to the output folder.

Modifiers, for each night look and corona choice, and their names in DriftPhysicsV:

    dpv_<look>_<coronas>    look: dark, contrast, or overexposed; coronas: normal, off, or alloff
    dpv_coronas_<coronas>   coronas off or alloff alone

Coronas off set only their size, to -100: a modifier's strength blends each value toward the game's, and the game
clamps the size at 0, so they stay off at any strength above about 1%. Distant lights don't use the size and stay as
they are; a negative brightness would turn them black. All off also sets the brightness to 0, which hides distant
lights: at any brightness above it, their dots vanishing as the game swaps in the real light shows.
"""
import glob
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(ROOT, "tools"))
import rpf  # noqa: E402

ARCHIVE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "dlc.rpf")
DEVICE = "driftphysicsv"
MODS_FILE = "timecycle_mods_driftphysicsv.xml"

# Night looks: name, and the vanilla modifier whose values it copies.
LOOKS = [("dark", "superDARK"), ("contrast", "mp_x17dlc_base_darkest"), ("overexposed", "mp_x17dlc_base_dark")]
# Corona choices: name, and the variables they set; None leaves the look's own.
CORONAS = [
    ("normal", None),
    ("off", {"sprite_size": -100.0}),
    ("alloff", {"sprite_size": -100.0, "sprite_brightness": 0.0}),
]

MODIFIER = re.compile(r'  <modifier name="([^"]+)" numMods="\d+" userFlags="(\d+)">\r?\n(.*?)  </modifier>', re.S)
VAR = re.compile(r"    <(\w+)>([^<]*)</\1>")


def read_vanilla(folder):
    """Each vanilla modifier's userFlags and its variables, in file order."""
    mods = {}
    for path in sorted(glob.glob(os.path.join(folder, "timecycle_mods_*.xml"))):
        text = open(path, encoding="utf-8", newline="").read()
        for match in MODIFIER.finditer(text):
            mods[match.group(1)] = (match.group(2), VAR.findall(match.group(3)))
    return mods


def with_coronas(variables, coronas):
    """The variables with the coronas' set, replaced where the look has them."""
    if coronas is None:
        return list(variables)
    values = dict(coronas)
    out = [(name, f"{values.pop(name):.3f} 0.000") if name in values else (name, value) for name, value in variables]
    return out + [(name, f"{value:.3f} 0.000") for name, value in values.items()]


def modifier(name, flags, variables):
    lines = [f'  <modifier name="{name}" numMods="{len(variables)}" userFlags="{flags}">']
    lines += [f"    <{var}>{value}</{var}>" for var, value in variables]
    lines.append("  </modifier>")
    return lines


def content_xml():
    path = f"dlc_{DEVICE}:/data/{MODS_FILE}"
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<CDataFileMgr__ContentsOfDataFileXml>
  <disabledFiles />
  <includedXmlFiles />
  <includedDataFiles />
  <dataFiles>
    <Item>
      <filename>{path}</filename>
      <fileType>TIMECYCLEMOD_FILE</fileType>
      <overlay value="false" />
      <disabled value="true" />
      <persistent value="false" />
    </Item>
  </dataFiles>
  <contentChangeSets>
    <Item>
      <changeSetName>{DEVICE}_AUTOGEN</changeSetName>
      <filesToDisable />
      <filesToEnable>
        <Item>{path}</Item>
      </filesToEnable>
      <txdToLoad />
      <txdToUnload />
      <residentResources />
      <unregisterResources />
    </Item>
  </contentChangeSets>
  <patchFiles />
</CDataFileMgr__ContentsOfDataFileXml>
"""


def setup2_xml():
    return f"""<?xml version="1.0" encoding="UTF-8"?>
<SSetupData>
  <deviceName>dlc_{DEVICE}</deviceName>
  <datFile>content.xml</datFile>
  <timeStamp>12/11/2026 00:00:00</timeStamp>
  <nameHash>{DEVICE}</nameHash>
  <contentChangeSetGroups>
    <Item>
      <NameHash>GROUP_STARTUP</NameHash>
      <ContentChangeSets>
        <Item>{DEVICE}_AUTOGEN</Item>
      </ContentChangeSets>
    </Item>
  </contentChangeSetGroups>
  <type>EXTRACONTENT_COMPAT_PACK</type>
  <order value="9" />
</SSetupData>
"""


def write(path, content):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as fh:
        fh.write(content)


def main():
    src, out = sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else None
    vanilla = read_vanilla(src)
    missing = [source for _, source in LOOKS if source not in vanilla]
    if missing:
        sys.exit(f"not in the vanilla files: {', '.join(missing)}")
    lines = ['<?xml version="1.0" encoding="UTF-8"?>', "", '<timecycle_modifier_data version="1.000000">']
    names = []
    for look, source in LOOKS:
        flags, variables = vanilla[source]
        for coronas, values in CORONAS:
            names.append(f"dpv_{look}_{coronas}")
            lines += modifier(names[-1], flags, with_coronas(variables, values))
    for coronas, values in CORONAS:
        if values is not None:
            names.append(f"dpv_coronas_{coronas}")
            lines += modifier(names[-1], "0", with_coronas([], values))
    lines.append("</timecycle_modifier_data>")
    texts = {f"data/{MODS_FILE}": "\n".join(lines) + "\n", "content.xml": content_xml(), "setup2.xml": setup2_xml()}
    # The game's own XML has CRLF line endings.
    files = {path: text.replace("\n", "\r\n").encode("utf-8") for path, text in texts.items()}
    write(ARCHIVE, rpf.pack(files))
    if out:
        for path, content in files.items():
            write(os.path.join(out, path), content)
    print(f"{len(names)} modifiers: {', '.join(names)}")


if __name__ == "__main__":
    main()
