"""G5 (round 3): activities.json for the player from Assets/_Veyra/Data/location_registry.csv.

The CSV is not shipped in the player and WorldData's locations carry no radius or end point, so this writes the activity
subset (id, name, category, Unity position, radius, end point, length) to Resources/Activities/activities.json.
Unity = (x - 4000, elevation, y - 3000) as in Core/WorldCoordinates. EditMode test ActivityDataTests keeps it in sync.
Usage: python -I Tools/Data/build_activities.py
"""
import csv, json, re, sys

# --- E0.1b paths ---
# Project root: VEYRA_PROJECT if set; else the folder that holds Tools/, found from this file's location or else the
# current folder (E:/VeyraCity on the original PC); else E:/VeyraCity as before.
import os
_vc_file = globals().get('__file__')
_vc_root = os.environ.get('VEYRA_PROJECT') or ''
if not _vc_root:
    _vc_root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(_vc_file)))) if _vc_file else ''
    if not (_vc_root and os.path.isfile(os.path.join(_vc_root, 'ProjectSettings', 'ProjectVersion.txt'))):
        try:
            _vc_root = os.getcwd()
        except OSError:  # the current folder no longer exists
            _vc_root = ''
        if not (_vc_root and os.path.isfile(os.path.join(_vc_root, 'ProjectSettings', 'ProjectVersion.txt'))):
            _vc_root = 'E:/VeyraCity'
VC_PROJECT = os.path.abspath(_vc_root).replace('\\', '/')
SRC = VC_PROJECT + '/Assets/_Veyra/Data/location_registry.csv'
DST = VC_PROJECT + '/Assets/_Veyra/Resources/Activities/activities.json'
ROADS = VC_PROJECT + '/Assets/_Veyra/Resources/World/roads.json'
ROUTES = VC_PROJECT + '/Assets/_Veyra/Resources/World/routes.json'
# --- end E0.1b paths ---
CATS = ['Speed zone', 'Drift zone', 'Drag strip', 'Stunt jump', 'Collectible area', 'Photo challenge', 'Hidden shortcut',
        'Scenic viewpoint', 'Time trial / test', 'Garage', 'Hidden garage / barn find', 'Dealership', 'Delivery hub', 'Car meet']


def route_by_road():
    """Road name -> id of a race route that runs on that road alone (time trials reuse it)."""
    roads = json.load(open(ROADS, encoding='utf-8'))
    roads = roads[next(iter(roads))]
    name = {r['id']: r.get('name') for r in roads}
    out = {}
    for r in json.load(open(ROUTES, encoding='utf-8'))['routes']:
        if len(r['roads']) == 1 and name.get(r['roads'][0]):
            out.setdefault(name[r['roads'][0]], r['id'])
    return out


def main():
    out = []
    by_road = route_by_road()
    with open(SRC, encoding='utf-8') as f:
        for r in csv.DictReader(f):
            if r['category'] not in CATS:
                continue
            x, y, e = float(r['x_m']), float(r['y_m']), float(r['elevation_m'] or 0)
            a = {'id': r['id'], 'name': r['name'], 'category': r['category'],
                 'x': round(x - 4000, 2), 'y': round(e, 2), 'z': round(y - 3000, 2),
                 'radius': 0.0, 'hasEnd': False, 'ex': 0.0, 'ez': 0.0, 'length': 0.0, 'route': '', 'count': 0}
            d = r['details'] or ''
            m = re.search(r'radius\s+([\d.]+)\s*m', d)
            if m: a['radius'] = float(m.group(1))
            m = re.search(r'end=\(([-\d.]+),\s*([-\d.]+)\)', d)
            if m:
                a['hasEnd'] = True
                a['ex'] = round(float(m.group(1)) - 4000, 2)
                a['ez'] = round(float(m.group(2)) - 3000, 2)
            m = re.search(r'length\s+([\d.]+)\s*m', d)
            if m: a['length'] = float(m.group(1))
            if r['category'] == 'Time trial / test':
                a['route'] = by_road.get(r['road'], '')
            if r['category'] == 'Collectible area':
                m = re.match(r'\s*(\d+)\s', r['description'] or '')
                a['count'] = int(m.group(1)) if m else 8
            out.append(a)
    import os
    os.makedirs(os.path.dirname(DST), exist_ok=True)
    with open(DST, 'w', encoding='utf-8', newline='\n') as f:
        json.dump({'activities': out}, f, indent=1, ensure_ascii=False)
        f.write('\n')
    print(f'{len(out)} activities -> {DST}')

if __name__ == '__main__':
    sys.exit(main())
