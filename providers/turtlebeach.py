"""Turtle Beach Stealth Pro II (10f5:229b): the wireless transmitter, which is also the dock.

The headset itself has no USB id; its battery reaches Windows only through the
transmitter. The transmitter speaks the same 62-byte vendor-report family as the Audeze
Maxwell - on the vendor collection (usage page 0xFF13, usage 0x0001) an output report 0x06
is answered on input report 0x07 - but its records are JSON documents with hex-numbered
keys instead of binary markers.

The reference is the vendor's own app: a capture of Swarm II talking to the transmitter
(issue #173) shows the app asking for each record by name with a 62-byte output report,
and the request for the "GSI" (general status info) record - its tail is the ASCII name
"a\\0SGSI" - is answered, split across the next input reports, with the document

    {"OR":"GSI","KVP":{"200":"1", ..., "220":"<name>", ..., "240":"<level>", ..., "2e0":"1"}}

Key "240" is the battery percentage: 86 in the capture, at the moment Swarm II's own
screen said "86%" for the same headset. Key "220" is the headset's name (what the user
renamed it to in Swarm II; "My Headset" out of the box). Each input report is framed
``07 <len> 00 <len bytes>``; the envelope around a record (the ``05 5b ..`` prefix and the
``61 .. 62 32 .. 21 01 ff`` marker before the JSON) sits between records and is skipped by
the JSON scan. The transmitter also pushes key updates by itself (``{"UP":"GSI",...}``
with only the changed keys), so a poll that reads a push carries it as well.

Reading replays the app's own asks. First the session opener (the "SInf" ask, byte for
byte from capture packet 150) - the device answers it with its whole state dump within
about 30 ms (packets 151-168), and a record ask outside that session is met with idle
frames only, which is exactly what the first test builds saw on real hardware. Then the
GSI ask (byte for byte from packet 616): its length byte counts the 24 content bytes
from byte 3 up to and including the record name at bytes 21-26, and the request token
after ``01 44`` comes back echoed in the answer's envelope. A third ask carries the same
frame with the token a fresh session's counter would start at - the capture's own index
ask (packet 280) carries it there; that token is INFERRED, not in the capture (review by
@ahmedkhursheed23). It is kept because the reporter's on-battery diagnostics (#173) show
it is the ask that answers there when the captured token's one does not: 77 % within 3
replies. The fallback's budget is shortened after a silent opener and record ask, and a
total read cap bounds a dead channel's read to about two seconds. The write is only ever
sent to the product ids in KNOWN and only to a vendor collection.

The headset itself, plugged in by its USB cable, enumerates as 10f5:229e with the same
vendor collection and is read the same way; both are one icon (FAMILY_KEY).

Unverified on hardware here: no Stealth Pro II. Two test builds on the reporter's unit
changed what is known: build 1's request was one byte short of the capture's, and build
2's byte-identical ask still got idle frames only - because it went out cold, without the
SInf opener. The opener and the record ask are byte-identical to the capture now, and a
test pins their offsets and tokens; the fallback's token is inferred, and its answers are
the reporter's diagnostics.

The charging state is the record's key `250`. The reporter's runs in #173 settled it by
diffing: on battery the full record reads {"230":"2","250":"0","280":"1","290":"2"},
on the cable {"230":"0","250":"1","280":"2","290":"4"} - the only strict 0/1 key
among the changes is 250, so that is the charging flag (230/280/290 move in enum-like
steps, transport or power source). A record without 250 counts as not charging.

The Stealth 700 Gen 3 (#211, @PaulRichez's reverse engineering) reaches the same JSON
record by a different route: its transmitter (10f5:2250 / 2251) and the headset's own USB
cable (10f5:2253 - he checked: it answers the same GET /GSI, and it is the headset, not a
third transmitter) answer nothing on a plain record ask because the record lives behind
the chip's CoAP server, so the read is the vendor app's own two-step tunnel - enable the
CoAP client (RACE id 0x9942, ``05 5A 02 00 42 99``) and then a CoAP GET /GSI inside RACE
id 0x9902 (``05 5A 0A 00 02 99 40 01 00 01 B3 47 53 49``) - and its payload is the same
GSI document (240 level, 220 name). Both paths share the parsers below, which is why the
two models live in one provider with one pid table.

Two differences from the Pro II's ids. The name comes from the USB product string
("Stealth 700X Gen 3", or "... headset" on the cable), not the on-device nickname in 220,
which defaults to "My Headset". And **charging is not reported**: on his run the record's
key 250 stayed "0" with the cable in and nothing else in the record moved, so 250 is not
the charging flag on this model (it is on the Pro II) - the 700's ids report charging
unknown rather than claiming "on battery". The dongle and the cable are one headset on two
transports, so they share one icon, ``STEALTH700_KEY``, as the Pro II's pair does.
"""
from __future__ import annotations

import json
import time
from typing import Dict, List, Optional, Tuple

import hid

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

TURTLEBEACH_VID = 0x10F5

# PID -> name. 0x229B is the Stealth Pro II's transmitter; during a plug-in it enumerates
# twice (the first pass, dev 14 in the capture, has no ff13 collection yet), and only the
# full enumeration is read. 0x229E is the headset itself on its USB cable - the same
# records over the same collection.
# The Xbox transmitter 10f5:2285 uses this same exchange: reporter-confirmed
# detection and battery level in #401, implemented by PR #423. No new wire frames.
KNOWN = {
    0x229B: "Turtle Beach Stealth Pro II",
    0x229E: "Turtle Beach Stealth Pro II",
    0x2285: "Turtle Beach Stealth Pro II Xbox",
    0x2250: "Turtle Beach Stealth 700 Gen 3",
    0x2251: "Turtle Beach Stealth 700 Gen 3",
    0x2253: "Turtle Beach Stealth 700 Gen 3 headset",
    0x2262: "Turtle Beach Stealth 700 Gen 3 (PC)",
    0x225E: "Turtle Beach Atlas Air",
    0x2232: "Turtle Beach Stealth 600X Gen 3",
}

# Atlas Air is confirmed in #310; Stealth 600X (#239) still lacks a verified
# exchange. Retain its protocol fixtures without opening it in a stable build.
ENABLED_PIDS = frozenset((0x229B, 0x229E, 0x2285, 0x2250, 0x2251, 0x2253, 0x2262,
                           0x225E))

# The Stealth 700 Gen 3 reads through the CoAP tunnel (#211): 2250/2251 are its
# transmitters, 2253 the headset on its own USB cable (its author's hardware run). The
# Stealth Pro II ids read through the Swarm II SInf/GSI asks. Same record, same parsers.
COAP_PIDS = frozenset((0x2250, 0x2251, 0x2253, 0x2262))
# These models keep their own names and icon keys rather than the Pro II family key.
DUAL_PIDS = frozenset((0x225E, 0x2232))
# #310's confirmed build (e5a43e0) reports charging only through SInf/GSI; its
# CoAP path always returns charging unknown. Keep that confirmed Atlas Air read,
# including while silent, without enabling the 700's CoAP client on this target.
# The held 600X exchange remains available only for experimental protocol tests.
COAP_FALLBACK_PIDS = frozenset((0x2232,))
ATLAS_KEY = "turtlebeach:atlasair"
DUAL_KEYS = {0x225E: ATLAS_KEY, 0x2232: "turtlebeach:stealth600x"}
# The 700's dongle and cable are one headset (#211, as the Pro II's pair is): one icon,
# so plugging the cable does not add a second entry.
STEALTH700_KEY = "turtlebeach:stealth700"

# One icon for the model: the transmitter and the headset on its own cable are the same
# headset (the rule the Cloud II / Cloud III work set), and either source alone is enough.
FAMILY_KEY = "turtlebeach:stealthpro2"

VENDOR_USAGE_PAGE = 0xFF13
VENDOR_USAGE = 0x0001

MSG_SIZE = 62
REPORT_ID_IN = 0x07
OUT_REPORT_ID = 0x06
# The Stealth 700 Gen 3's tunnel (#211, @PaulRichez's write-up): a RACE command is
# ``05 5A <len16 LE> <id16 LE> <payload>`` with len counting the two id bytes; the CoAP
# GET carries ``40 01 00 01`` and the path as a Uri-Path option (0xB0 | len).
RACE_COAP_CLIENT_ENABLE = 0x9942
RACE_COAP_USB = 0x9902
COAP_ENABLE_PAUSE = 0.3          # the chip needs a moment after the client is enabled
COAP_POLL_DELAY = 0.03           # his read loop's cadence
COAP_READS = 30                  # 30 x 30 ms after the GET (stops early on the record)
PACKET_DELAY = 0.060      # the cadence of the vendor app's own asks (and HeadsetControl's)
MAX_READS = 16            # the GSI record arrived within 4-5 replies in the capture
SINF_READS = 10           # the state dump came as 8 frames within 30 ms in the capture
FRESH_SHORT_READS = 5     # after a silent opener and record ask the fallback still goes
                          # out, but short: where it answered on the reporter's unit, it
                          # did so within 3 reads (#173 diagnostics, #194 review)
TOTAL_READS = 32          # hard cap across the asks of one read (~1.9 s at 60 ms)
ASLEEP_KEEP = 300         # s: a transmitter that is present but answers no record
                          # (Swarm II holds the headset's channel while it is open)
                          # keeps its last level greyed out, as the other receiver
                          # providers do - measured on the reporter's unit (#173)

# Swarm II's request for the GSI record, as captured (packet 616): output report 6, 62
# bytes. Byte 1 is the content length (24), counted from byte 3 up to and including the
# record name; the name sits at bytes 21-26 ("a\0SGSI" = ask SGSI) and byte 27 is 0.
# Only ever sent to the product ids in KNOWN.
ASK_GSI = bytes.fromhex(
    "061800055a1400029948014414040000"
    "00000000006100534753490000000000"
    "00000000000000000000000000000000"
    "0000000000000000000000000000"
)

# The same ask with the token a fresh session would use - INFERRED, not in the capture:
# the capture's 44-type asks carry (0x10 + n, n) with n counting them (packet 280, the
# index ask, is the first, `11 01`; packet 616 is the fourth, `14 04`), so when the
# captured token is not the one a new session takes, this is the shape it starts at. The
# reporter's on-battery diagnostics (#173) show it is the ask that answers there when the
# captured token's one does not, so it stays the fallback (review by @ahmedkhursheed23).
ASK_GSI_FRESH = ASK_GSI[:12] + bytes([0x11, 0x01]) + ASK_GSI[14:]

# Swarm II's first ask, "SInf" (session info), byte for byte from capture packet 150;
# the device answers it with its whole state dump, and without it a record ask is met
# with idle frames only (#173, test builds 1 and 2).
ASK_SINF = bytes.fromhex(
    "061800055a140002994801c04a010000"
    "0000000000610053496e660000000000"
    "00000000000000000000000000000000"
    "0000000000000000000000000000"
)

GSI_KEY_LEVEL = "240"
GSI_KEY_NAME = "220"
GSI_KEY_CHARGING = "250"             # the charging state (see the module docstring)


def race_frame(cmd_id: int, payload: bytes = b"") -> bytes:
    """A RACE command: ``05 5A <len16 LE> <id16 LE> <payload>``, len counting the ids."""
    n = len(payload) + 2
    return bytes([0x05, 0x5A, n & 0xFF, (n >> 8) & 0xFF,
                  cmd_id & 0xFF, (cmd_id >> 8) & 0xFF]) + payload


def coap_get(path: str) -> bytes:
    """A CoAP GET with the path as a Uri-Path option (0xB0 | len)."""
    return bytes([0x40, 0x01, 0x00, 0x01, 0xB0 | len(path)]) + path.encode("ascii")


def strip_frames(frames) -> bytes:
    """The payload bytes of the framed replies: ``07 <len> 00`` then ``len`` bytes.

    A reply that is not a framed input report (or shorter than its own length byte) is
    skipped rather than trusted.
    """
    out = bytearray()
    for f in frames:
        if len(f) < 3 or f[0] != REPORT_ID_IN:
            continue
        n = min(f[1], len(f) - 3)
        out += bytes(f[3:3 + n])
    return bytes(out)


def json_documents(blob) -> List[dict]:
    """Every JSON object in the payload stream, in order; envelope bytes are skipped.

    A bracket counter, not a regex: documents carry nested objects and the scan must stop
    at the document's own closing brace, not an inner one. Bytes outside printable ASCII
    cannot occur inside a document (the envelopes are always between them), so a control
    byte abandons that candidate and the scan moves on to the next opening brace.
    """
    text = bytes(blob)
    docs: List[dict] = []
    i = 0
    n = len(text)
    while True:
        s = text.find(b'{"', i)
        if s < 0:
            break
        depth = 0
        in_str = False
        esc = False
        end = None
        j = s
        while j < n:
            c = text[j]
            if in_str:
                if esc:
                    esc = False
                elif c == 0x5C:          # backslash
                    esc = True
                elif c == 0x22:          # closing quote
                    in_str = False
            elif c == 0x22:
                in_str = True
            elif c == 0x7B:              # {
                depth += 1
            elif c == 0x7D:              # }
                depth -= 1
                if depth == 0:
                    end = j + 1
                    break
            elif c < 0x20:
                break
            j += 1
        if end is None:
            i = s + 1
            continue
        try:
            docs.append(json.loads(text[s:end].decode("ascii")))
        except (ValueError, UnicodeDecodeError):
            pass
        i = end
    return docs


def status_from_documents(docs) -> Tuple[Optional[int], Optional[str]]:
    """-> (level, name): the newest GSI values for ``240``/``220`` seen, either may be None.

    A pushed update carries only the keys that changed (``{"UP":"GSI","KVP":{"290":"2"}}``
    was one in the capture), so the two keys are tracked separately and a document without
    one does not clear the other.
    """
    level: Optional[int] = None
    name: Optional[str] = None
    for d in docs:
        if (d.get("UP") or d.get("OR")) != "GSI":
            continue
        kvp = d.get("KVP")
        if not isinstance(kvp, dict):
            continue
        value = kvp.get(GSI_KEY_NAME)
        if isinstance(value, str) and value:
            name = value
        if GSI_KEY_LEVEL in kvp:
            try:
                v = int(kvp[GSI_KEY_LEVEL])
            except (TypeError, ValueError):
                v = None
            if v is not None and 0 <= v <= 100:
                level = v
    return level, name


def charging_from_documents(docs) -> Optional[bool]:
    """The charging state from a status record, or None when no document carried
    key 250. The newest document with the key wins; partial updates without it leave
    the state as Not-answered (the icon then simply does not claim a charge)."""
    for doc in reversed(docs):
        if (doc.get("UP") or doc.get("OR")) != "GSI":
            continue
        kvp = doc.get("KVP")
        if not isinstance(kvp, dict):
            continue
        value = kvp.get(GSI_KEY_CHARGING)
        if value is not None:
            return str(value) == "1"
    return None


def _status_record(frames) -> Optional[dict]:
    """The newest status document of a read, for the diagnostics: printing the whole
    record on a successful read is what lets two runs - on battery and on the cable -
    be compared key by key, so the charging key can be told apart from the rest."""
    docs = json_documents(strip_frames(frames))
    for doc in reversed(docs):
        kvp = doc.get("KVP")
        if isinstance(kvp, dict) and (GSI_KEY_LEVEL in kvp or GSI_KEY_NAME in kvp):
            return doc
    return docs[-1] if docs else None


def is_vendor_interface(d: dict) -> bool:
    return d.get("usage_page") == VENDOR_USAGE_PAGE and d.get("usage", 0) == VENDOR_USAGE


class TurtleBeachProvider(Provider):
    name = "turtlebeach"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Dict[str, Tuple[int, bool, float]] = {}

    # ---- low level -------------------------------------------------------
    def _read_status(self, path, pid: int = 0x229B
                     ) -> Tuple[Optional[int], Optional[str], Optional[bool]]:
        """Read a model's GSI record through whichever of the two exchanges it speaks.

        The Stealth 700 Gen 3 ids use the CoAP tunnel; the Pro II and confirmed
        Atlas Air (#310) use SInf/GSI. Only an explicitly allowed experimental
        model gets the tunnel after silent asks.
        """
        if pid in COAP_PIDS:
            return self._read_coap(path)
        level, name, charging = self._read_sinf(path)
        if level is None and pid in COAP_FALLBACK_PIDS:
            self._diag.append("    (the Swarm II asks gave nothing; trying the CoAP tunnel)")
            coap = self._read_coap(path)
            if coap[0] is not None:
                return coap
            self._diag.append("    (the CoAP tunnel gave nothing either)")
        return level, name, charging

    def _read_sinf(self, path
                   ) -> Tuple[Optional[int], Optional[str], Optional[bool]]:
        """The Swarm II asks: the SInf session opener, then the GSI record."""
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"    open: {e}")
            return None, None, None
        frames: List[bytes] = []
        level = None
        name = None
        try:
            # the session opener first, then the GSI ask; the dump may already carry
            # the level (a pushed 240), in which case no record ask is needed
            payload_seen = False     # a reply carried bytes past its own framing
            budget = TOTAL_READS     # hard cap across the asks of one read
            for tag, request, reads in (("SInf", ASK_SINF, SINF_READS),
                                        ("GSI", ASK_GSI, MAX_READS),
                                        ("GSI fresh token", ASK_GSI_FRESH, MAX_READS)):
                if level is not None:
                    break
                if tag == "GSI fresh token" and not payload_seen:
                    # only idle frames answered the opener and the record ask: the
                    # fallback still goes out - it is the ask that answers on the
                    # reporter's unit (#173) - but on a short budget
                    reads = min(reads, FRESH_SHORT_READS)
                    self._diag.append("    (opener and record ask were silent; "
                                      "the fallback goes out short)")
                try:
                    sent = dev.write(request)
                except (OSError, ValueError) as e:
                    self._diag.append(f"    {tag} write: {e}")
                    return level, name, None
                if sent != len(request):
                    self._diag.append(f"    {tag} write returned {sent} of {len(request)} bytes")
                    continue
                got = 0
                for _ in range(reads):
                    if budget <= 0:
                        self._diag.append(f"    {tag}: the read budget is spent")
                        break
                    budget -= 1
                    time.sleep(PACKET_DELAY)
                    try:
                        frame = dev.get_input_report(REPORT_ID_IN, MSG_SIZE)
                    except (OSError, ValueError) as e:
                        self._diag.append(f"    {tag} read: {e}")
                        break
                    if frame:
                        frames.append(bytes(frame))
                        got += 1
                        if len(frame) > 3 and frame[1] > 0:
                            payload_seen = True
                    level, name = status_from_documents(json_documents(strip_frames(frames)))
                    if level is not None:
                        break
                self._diag.append(f"    {tag}: {got} replies")
            charging = charging_from_documents(json_documents(strip_frames(frames)))
            if level is not None:
                self._diag.append(f"    -> {name or 'the headset'!r}: {level}%"
                                  + (", charging" if charging else ""))
                record = _status_record(frames)
                if record is not None:
                    self._diag.append("    status record: "
                                      + json.dumps(record, separators=(",", ":")))
            else:
                self._diag.append(f"    no GSI record in {len(frames)} replies"
                                  + (f", last: {hexdump(frames[-1])}" if frames else ""))
            return level, name, charging
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _read_coap(self, path) -> Tuple[Optional[int], Optional[str], Optional[bool]]:
        """The Stealth 700 Gen 3's read: CoAP GET /GSI tunnelled in RACE (#211).

        His frames, byte for byte: the client enable, a pause, the tunnelled GET, then the
        GSI document in the replies. The loop stops as soon as the record carries a level
        (his review of #211: the full 30-read window was waited out needlessly).
        """
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"    open: {e}")
            return None, None, None
        try:
            def send(frame: bytes) -> bool:
                buf = [OUT_REPORT_ID, len(frame) & 0xFF, (len(frame) >> 8) & 0xFF] + list(frame)
                buf += [0] * (MSG_SIZE - len(buf))
                try:
                    sent = dev.write(buf)
                except (OSError, ValueError) as e:
                    self._diag.append(f"    write: {e}")
                    return False
                if sent is not None and sent < 0:
                    self._diag.append(f"    write refused ({sent})")
                    return False
                return True

            def drain(n: int) -> None:
                for _ in range(n):
                    try:
                        dev.get_input_report(REPORT_ID_IN, MSG_SIZE)
                    except (OSError, ValueError):
                        pass

            drain(5)
            if not send(race_frame(RACE_COAP_CLIENT_ENABLE)):
                return None, None, None
            time.sleep(COAP_ENABLE_PAUSE)
            drain(5)
            if not send(race_frame(RACE_COAP_USB, coap_get("GSI"))):
                return None, None, None
            frames: List[bytes] = []
            level = None
            name = None
            for _ in range(COAP_READS):
                time.sleep(COAP_POLL_DELAY)
                try:
                    frame = dev.get_input_report(REPORT_ID_IN, MSG_SIZE)
                except (OSError, ValueError) as e:
                    self._diag.append(f"    read: {e}")
                    break
                if not frame:
                    continue
                frames.append(bytes(frame))
                docs = json_documents(strip_frames(frames))
                level, name = status_from_documents(docs)
                if level is not None:
                    break
            if level is None:
                docs = json_documents(strip_frames(frames))
                level, name = status_from_documents(docs)
            self._diag.append(f"    CoAP /GSI: {len(frames)} replies"
                              + (f"  -> {level}%" if level is not None else ", no level in them")
                              + (f", last: {hexdump(frames[-1])}"
                                 if level is None and frames else ""))
            record = _status_record(frames)
            if record is not None:
                self._diag.append("    status record: "
                                  + json.dumps(record, separators=(",", ":")))
            # charging stays unknown: key 250 does not move on this model (#211's author's
            # cable run), so it cannot be read as the Pro II's flag
            return level, name, None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    # ---- high level ------------------------------------------------------
    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        try:
            infos = hidlist.enumerate(TURTLEBEACH_VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(turtlebeach): %s", e)
            return []
        groups: Dict[Tuple[int, str], List[dict]] = {}
        for d in infos:
            pid = d["product_id"]
            if pid not in KNOWN:
                name = (d.get("product_string") or "").strip()
                line = (f"[TurtleBeach] pid={pid:04x} '{name}' is not a known model, "
                        f"not talking to it")
                if line not in self._diag:
                    self._diag.append(line)
                continue
            if pid not in ENABLED_PIDS:
                self._diag.append(f"[TurtleBeach] pid={pid:04x}: release hold; not opening")
                continue
            groups.setdefault((pid, d.get("serial_number") or ""), []).append(d)

        results: List[Tuple[str, str, Optional[int], Optional[bool]]] = []
        for (pid, serial), ifaces in sorted(groups.items()):
            if pid in COAP_PIDS:
                # his transmitter's product string names the model ("Stealth 700X Gen 3");
                # the on-device nickname in 220 is "My Headset" out of the box (#211)
                name = ((ifaces[0].get("product_string") or "").strip()
                        or KNOWN.get(pid) or f"TurtleBeach {pid:04x}")
                key = STEALTH700_KEY
            elif pid in DUAL_PIDS:
                name = (KNOWN.get(pid) or (ifaces[0].get("product_string") or "")
                        or f"TurtleBeach {pid:04x}").strip()
                key = DUAL_KEYS.get(pid, f"turtlebeach:{pid:04x}")
            else:
                name = (KNOWN.get(pid) or (ifaces[0].get("product_string") or
                                           f"TurtleBeach {pid:04x}")).strip()
                key = FAMILY_KEY
            self._diag.append(f"[TurtleBeach] {name} pid={pid:04x}, interfaces: {len(ifaces)}")
            # The vendor collection (usage page 0xFF13) is the only one that speaks this
            # protocol; the device's other collections (audio controls, a 000c:0001
            # consumer collection) answer nothing, so they are only tried when a device
            # has no 0xFF13 collection at all.
            cands = ([d for d in ifaces if is_vendor_interface(d)]
                     or [d for d in ifaces if d.get("usage_page") == VENDOR_USAGE_PAGE]
                     or [d for d in ifaces if (d.get("usage_page") or 0) >= 0xFF00])
            level = None
            charging = None
            if not cands:
                self._diag.append("    no vendor collection on this device "
                                  "(not writing to the standard collections)")
            else:
                for d in cands:
                    if len(cands) > 1:
                        self._diag.append(f"  iface={d.get('interface_number')} "
                                          f"usage={d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
                    level, _, charging = self._read_status(d["path"], pid)
                    if level is not None:
                        break
            results.append((key, name, level, charging))

        if not results:
            return []
        # One icon per headset (#155/#192): the Stealth Pro II's transmitter and its cable
        # share FAMILY_KEY, and the 700 Gen 3's dongle and its cable share STEALTH700_KEY. For
        # a key, the first source (in pid order) that carries a level wins, with its
        # charging state (key 250, module docstring). A None level shows the headset
        # without a percentage - the signal that it was seen but its level could not be
        # read - and a present-but-silent one keeps its last level greyed out.
        grouped: Dict[str, List[Tuple[str, Optional[int], Optional[bool]]]] = {}
        for key, name, level, charging in results:
            grouped.setdefault(key, []).append((name, level, charging))
        out: List[DeviceStatus] = []
        for key, rows in grouped.items():
            name = rows[0][0]
            shown = next((lv for _, lv, _ in rows if lv is not None), None)
            charging = next((ch for _, lv, ch in rows if lv is not None), None)
            # None is "cannot tell" (the 700 does not report charging) - keep it apart from
            # False, or the icon claims "on battery" for a model that never says
            chg = None if charging is None else bool(charging)
            if shown is not None:
                self._last[key] = (shown, chg, time.time())
            elif key in self._last:
                level, chg, when = self._last[key]
                if time.time() - when < ASLEEP_KEEP:
                    # present but silent (Swarm II holding the channel, the headset between
                    # charge cycles): keep the last level greyed out
                    self._diag.append(f"  -> {key}: no fresh record; keeping {level}% "
                                      "greyed out")
                    out.append(DeviceStatus(key, name, level, chg, False, "turtlebeach",
                                            kind="headset"))
                    continue
            self._diag.append("  -> " + key + (f": {shown}%" if shown is not None
                                               else ": no level from any source")
                              + (", charging" if charging else ""))
            out.append(DeviceStatus(key, name, shown, chg, True, "turtlebeach",
                                    kind="headset"))
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
