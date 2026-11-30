"""T3 evidence: the drive surface itself, a commit (default HEAD) vs the working tree, the same metric for both.
For every DS_<road>_<chunk>.asset (Unity YAML mesh, positions first in a 24-byte stride) the vertex rows (2 m apart along the road,
columns across it) are rebuilt, and along each column it counts
  - over-grade rows: a row-to-row height change more than 0.05 m beyond the class grade over that distance;
  - kinks: the row-to-row height change itself changing by more than 0.05 m from one row to the next (a step, or an abrupt crest or
    sag; a blend within the 1.2 %/4 m rule changes it by 0.012 m).
The commit's meshes are read straight from the Git LFS store (no checkout). Writes a per-road CSV and prints the totals and the roads
that got worse. Run from Git Bash (PowerShell has no python): python Tools/ds_profile_diff.py <project> <out.csv> [commit]"""
import os, re, sys, struct, subprocess, json, math, collections

proj, out = sys.argv[1], sys.argv[2]
REV = sys.argv[3] if len(sys.argv) > 3 else "HEAD"   # the commit to compare with
os.chdir(proj)
D = 'Assets/_Veyra/World/Generated/DriveSurface'
GRADE = {'MW': .05, 'EX': .085, 'HW': .09, 'AR': .08, 'CO': .10, 'MT': .15, 'GR': .15, 'SV': .05, 'RU': .10}
geo = json.load(open('Assets/_Veyra/Data/road_network_geometry.json', encoding='utf-8'))
cls = {r['id']: r['cls'] for r in geo['roads']}

def positions(text):
    n = int(re.search(r'm_VertexCount: (\d+)', text).group(1))
    hexdata = re.search(r'_typelessdata: ([0-9a-f]*)', text).group(1)
    raw = bytes.fromhex(hexdata)
    stride = len(raw) // n if n else 24
    return [struct.unpack_from('<3f', raw, i * stride) for i in range(n)]

def lfs_head(path):
    ptr = subprocess.run(['git', 'show', REV + ':' + path], capture_output=True).stdout.decode('utf-8', 'replace')
    m = re.search(r'oid sha256:([0-9a-f]{64})', ptr)
    if not m: return ptr
    oid = m.group(1)
    obj = os.path.join('.git', 'lfs', 'objects', oid[:2], oid[2:4], oid)
    return open(obj, encoding='utf-8').read()

def rows_of(p):
    # columns: consecutive vertices of a row lie close together; a row break jumps back across the road
    if len(p) < 4: return []
    d = [math.hypot(p[i + 1][0] - p[i][0], p[i + 1][2] - p[i][2]) for i in range(len(p) - 1)]
    med = sorted(d)[len(d) // 2]
    cols = next((i + 1 for i, x in enumerate(d) if x > 2.5 * med), len(p))
    return [p[k * cols:(k + 1) * cols] for k in range(len(p) // cols)]

def steps(rows, g):
    n, worst = 0, 0.0
    for k in range(len(rows) - 1):
        a, b = rows[k], rows[k + 1]
        for j in range(min(len(a), len(b))):
            dist = math.hypot(b[j][0] - a[j][0], b[j][2] - a[j][2])
            ex = abs(b[j][1] - a[j][1]) - g * dist
            if ex > 0.05: n += 1; worst = max(worst, ex)
    return n, worst

def kinks(rows):
    # a step or an abrupt crest / sag: the row-to-row height difference changes by more than 0.05 m from one 2 m row to the next
    # (a blend within the 1.2 %/4 m rule changes it by 0.012 m)
    n, worst = 0, 0.0
    for k in range(1, len(rows) - 1):
        a, b, c = rows[k - 1], rows[k], rows[k + 1]
        for j in range(min(len(a), len(b), len(c))):
            dd = abs((c[j][1] - b[j][1]) - (b[j][1] - a[j][1]))
            if dd > 0.05: n += 1; worst = max(worst, dd)
    return n, worst

per = collections.defaultdict(lambda: [0, 0.0, 0, 0.0, 0, 0, 0.0, 0, 0.0])
names = sorted(f for f in os.listdir(D) if f.startswith('DS_') and f.endswith('.asset'))
for f in names:
    road = f[3:f.rindex('_')]
    g = GRADE.get(cls.get(road, ''), .10)
    path = f'{D}/{f}'
    cur = rows_of(positions(open(path, encoding='utf-8').read()))
    try: old = rows_of(positions(lfs_head(path)))
    except Exception: old = []
    nc, wc = steps(cur, g); no, wo = steps(old, g)
    kc, vc = kinks(cur); ko, vo = kinks(old)
    r = per[road]
    r[0] += no; r[1] = max(r[1], wo); r[2] += nc; r[3] = max(r[3], wc); r[4] += 1
    r[5] += ko; r[6] = max(r[6], vo); r[7] += kc; r[8] = max(r[8], vc)
with open(out, 'w') as o:
    o.write('road,cls,chunks,over_grade_head,worst_head_m,over_grade_now,worst_now_m,kinks_head,worst_kink_head_m,kinks_now,worst_kink_now_m\n')
    for road, v in sorted(per.items()):
        o.write(f'{road},{cls.get(road, "")},{v[4]},{v[0]},{v[1]:.3f},{v[2]},{v[3]:.3f},{v[5]},{v[6]:.3f},{v[7]},{v[8]:.3f}\n')
t = [sum(v[i] for v in per.values()) for i in (0, 2, 5, 7)]
print(f'{len(names)} chunks on {len(per)} roads. Rows over the class grade by > 0.05 m: HEAD {t[0]}, now {t[1]}. '
      f'Kinks (row-to-row rise changes by > 0.05 m: steps, abrupt crests and sags): HEAD {t[2]}, now {t[3]}')
for road, v in sorted(per.items(), key=lambda kv: kv[1][7] - kv[1][5], reverse=True)[:12]:
    if v[5] or v[7]: print(f'  {road:12s} {cls.get(road, ""):3s} kinks HEAD {v[5]:5d} (worst {v[6]:.2f} m)  now {v[7]:5d} (worst {v[8]:.2f} m) | over-grade HEAD {v[0]} now {v[2]}')
