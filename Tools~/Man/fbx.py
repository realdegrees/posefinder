# Replaces the absolute paths that Blender writes into an FBX file by the bare file names. The length stays the same, so the file remains valid.
import re


def strip_paths(path):
    with open(path, "rb") as file:
        data = file.read()

    def bare(match):
        name = re.split(rb"[\\/]", match.group())[-1]
        return b"./" * ((len(match.group()) - len(name)) // 2) + b"/" * ((len(match.group()) - len(name)) % 2) + name

    # Strings are stored with their length in front.
    out, at = bytearray(data), 0
    for match in re.finditer(rb"S(....)(?=[A-Za-z]:[\\/]|/)", data, re.S):
        length = int.from_bytes(match.group(1), "little")
        text = data[match.end():match.end() + length]
        if 3 < length < 1024 and len(text) == length and re.fullmatch(rb"(?:[A-Za-z]:[\\/]|/)[ -~]+\.(?:blend|png)", text):
            out[match.end():match.end() + length] = bare(re.fullmatch(rb".+", text))
    with open(path, "wb") as file:
        file.write(out)
