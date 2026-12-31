"""Reads the tables and the maps of a client, through the type trees its bundles carry."""
import os
import re
from collections import Counter
from concurrent.futures import ProcessPoolExecutor

WORKERS = min(12, os.cpu_count() or 1)


def reads(unity):
    """From here on, bundles are read as those of this version of the editor, which they do not say."""
    import warnings
    import UnityPy
    from UnityPy.exceptions import UnityVersionFallbackWarning
    warnings.simplefilter('ignore', UnityVersionFallbackWarning)
    UnityPy.config.FALLBACK_UNITY_VERSION = unity


def table_rows(root, pointed=False):
    index = root['objectsById']
    refs = {r['rid']: r['data'] for r in root['references']['RefIds']}
    rows = {str(key): refs[value['rid']] for key, value in
            zip(index['m_keys'], index['m_values'], strict=True)}
    if len(rows) != len(index['m_keys']):
        raise ValueError(f'Duplicate key in {root["m_Name"]}')
    if not pointed:
        return rows
    own = {value['rid'] for value in index['m_values']}
    return rows, {rid: row for rid, row in refs.items() if rid not in own}


def read_table(directory, name, pointed=False):
    """A table as {id: row}; with `pointed`, also {rid: row} of what those rows point at."""
    import UnityPy
    path = directory / f'data_assets_{name}dataroot.asset.bundle'
    if not path.is_file():
        raise ValueError(f'Missing table bundle: {path}')
    root, = (obj for obj in UnityPy.load(str(path)).objects if obj.type.name == 'MonoBehaviour')
    return table_rows(root.read_typetree(), pointed)


def map_geometry(row):
    cells = dict(walk=[], edge=[], fight=[], opaque=[], red=[], blue=[])
    seen = set()
    for cell in row['cellsData']:
        n = cell['cellNumber']
        if not 0 <= n < 560 or n in seen:
            raise ValueError(f'Map {row["id"]}: invalid or duplicate cell {n}')
        seen.add(n)
        if cell['mov'] and not cell['farmCell']:
            # Outside the middle one stands too, but only to leave the map or because of an element there.
            cells['walk' if 2 <= n % 14 <= 11 and 6 <= n // 14 <= 34 else 'edge'].append(n)
            if not cell['havenbagCell']:
                cells['fight'].append(n)
        if not cell['los']:
            cells['opaque'].append(n)
        for team in ('red', 'blue'):
            if cell[team]:
                cells[team].append(n)
    cells['neighbors'] = [row[d + 'NeighbourId'] for d in ('right', 'bottom', 'left', 'top')]
    return cells


# Where a 3.6 map keeps what can be clicked: references in these lists of its mapData. The zaap is in
# boundingBoxes, and some maps list an element twice.
ELEMENT_LISTS = ('interactiveElements', 'boundingBoxes', 'animatedElements', 'sortableElements',
                 'foregroundElements', 'backgroundElements', 'refractionElements')
INTERACTIVE_ID = '<interactiveId>k__BackingField'


def map_elements(row):
    """A map's interactive elements as imported/interactive_elements.json has them: [{e: id, c: cell, g: gfx}].

    The id is the one the server declares in the jss. Client 3.6 writes it as m_interactionId on the
    elements of mapData; 3.8 has no mapData and no such field: its elements are references of class
    ClientInteractiveMapElement or ClientInteractiveMapAnimatedElement, the id in their interactiveId. An
    animated one carries its cell; a still one stands on the cell of the middleground entry that lists it.
    The cell of an element drawn for a neighbouring map is clamped; element_copies.resolve() adds its real one.
    """
    found, _ = _read_elements(row)
    return sorted(found.values(), key=lambda element: element['e'])


def map_positions(row):
    """{element id: (x, y)}: where each element of map_elements(row) is drawn, when the map says it."""
    return _read_elements(row)[1]


def _read_elements(row):
    from element_copies import drawn_at
    refs = {ref['rid']: ref for ref in row.get('references', {}).get('RefIds', [])}
    found, positions = {}, {}

    def put(element, cell, gfx, data):
        # An element listed twice keeps the entry that has a cell.
        if element in found and not cell:
            return
        found[element] = dict(e=int(element), c=int(cell or 0), g=int(gfx or 0))
        at = drawn_at(data)
        if at is None:
            positions.pop(int(element), None)
        else:
            positions[int(element)] = at

    if 'mapData' in row:
        for name in ELEMENT_LISTS:
            for entry in row['mapData'].get(name) or []:
                data = (refs.get(entry['rid'], {}).get('data') or {}) if set(entry) == {'rid'} else entry
                if data.get('m_interactionId'):
                    put(data['m_interactionId'], data.get('cellId'), data.get('gfxId'), data)
        return found, positions
    owner = {}
    for layer in ('backgroundMapElements', 'middlegroundMapElements', 'foregroundMapElements'):
        for entry in row.get(layer) or []:
            for ref in entry.get('mapElements') or []:
                owner[ref['rid']] = entry.get('cellId')
    for rid, ref in refs.items():
        data = ref.get('data') or {}
        if 'Interactive' in ref['type']['class'] and data.get(INTERACTIVE_ID):
            put(data[INTERACTIVE_ID], data['cellId'] if data.get('cellId') is not None else owner.get(rid), data.get('gfxId'),
                data)
    return found, positions


def map_scene(row):
    """What a map plays and what it is drawn with: its staging sequences, the elements they name and its drawings.

    A name (stagingId) stands on a layer's entry or on an animated element; its element is 0 when it cannot be clicked."""
    refs = {ref['rid']: ref for ref in row.get('references', {}).get('RefIds', [])}
    stagings = [(ref['data']['uniqueId'], ref['data']['id']) for ref in refs.values() if ref['type']['class'] == 'StagingSequence']
    named, drawn = [], Counter()

    def put(name, cell, data):
        drawn[data.get('gfxId') or 0] += 1
        if name:
            named.append((name, int(cell or 0), int(data.get(INTERACTIVE_ID) or 0)))

    for layer in ('backgroundMapElements', 'middlegroundMapElements', 'foregroundMapElements'):
        for entry in row.get(layer) or []:
            for ref in entry.get('mapElements') or []:
                put(entry.get('stagingId'), entry.get('cellId'), refs.get(ref['rid'], {}).get('data') or {})
    for entry in row.get('mapAnimatedElements') or []:
        data = (refs.get(entry['rid'], {}).get('data') or {}) if set(entry) == {'rid'} else entry
        put(data.get('stagingId'), data.get('cellId'), data)
    moving = {ref['data'].get('gfxId') for ref in refs.values() if 'Animated' in ref['type']['class'] and (ref.get('data') or {}).get(INTERACTIVE_ID)}
    return dict(stagings=stagings, named=named, drawn=drawn, moving=moving)


def read_map(directory, key):
    """One map's row, as the client writes it."""
    import UnityPy
    for name, pointer in UnityPy.load(str(directory / f'mapdata_assets_world_{key >> 18}.bundle')).container.items():
        if name == f'map_{key}.asset':
            return pointer.deref().read_typetree()
    raise ValueError(f'The client has no map {key}')


def _bundle(job):
    """The maps of one bundle, and where each of their elements is drawn."""
    import UnityPy
    path, unity = job
    reads(unity)
    maps, positions = {}, {}
    for name, pointer in UnityPy.load(str(path)).container.items():
        match = re.fullmatch(r'map_(\d+)\.asset', name)
        if not match:
            continue
        key = match[1]
        row = pointer.deref().read_typetree()
        if key in maps or key != str(row['id']):
            raise ValueError(f'Duplicate or mismatched map {name} in {path}')
        found, drawn = _read_elements(row)
        maps[key] = dict(map_geometry(row), **map_scene(row), elements=sorted(found.values(), key=lambda element: element['e']))
        positions.update(((key, element), at) for element, at in drawn.items())
    return maps, positions


def read_maps(directory, expected, unity):
    import element_copies
    maps, positions = {}, {}
    with ProcessPoolExecutor(WORKERS) as pool:
        for some, drawn in pool.map(_bundle, [(path, unity) for path in sorted(directory.glob('mapdata_assets_*.bundle'))], chunksize=8):
            if maps.keys() & some.keys():
                raise ValueError('The same map in two bundles')
            maps.update(some)
            positions.update(drawn)
    if maps.keys() != expected:
        raise ValueError('Map geometry IDs differ from the client metadata catalogue')
    # The elements a map draws for its neighbours get their home cell too, the one the official server sends.
    element_copies.resolve({key: row['elements'] for key, row in maps.items()}, positions)
    return maps
