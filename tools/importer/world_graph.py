"""The passages of the client's own world graph, as the teleport catalogue the server imports.

The client ships the graph its pathfinding walks (Core.PathFinding.WorldPathfinding.PathFindingData) as an
Addressables asset: Assets/Content/World/world-graph.asset in aa/StandaloneWindows64/worldassets_assets_all.bundle,
with its type tree, in 3.6.10.11 as in 3.8. Each edge goes from a map to a map (its m_to is the destination: a
scroll's own m_transitionMapId is the raw neighbour, often a map that does not exist) and lists the transitions
that make it: 1 and 2 the borders, 8 a cell stepped on, 32 an element used, with the element's id, its cell, the
client's skill and the client's own criterion, which the catalogue keeps as it is written.

The graph has no arrival cell: it is approximated by the cell of the element that leads back, by the free
walkable cell nearest the star that leads back, or by the middle of the map where nothing leads back, and the server
snaps it to a walkable one on landing; every row says so (arrivalCellIsApproximate, confidence). Inside a dungeon,
where the end of a fight is what moves between rooms, a way without a door back is only counted (oneWayInDungeons).

An element with several destinations (a lift, a dungeon's instanced rooms, a terrace per quest) has them all when
their criteria tell them apart: the first that holds is the one. Otherwise its rows come switched off as "ambiguous",
for the importer to store without choosing one; the ways it opens are written in content/interactives/ways.json.

Pm in a criterion is the map the player stands on. Where several maps share one network of doors (the Keleto
canals of Srambad), the client hangs every map's transition on each map's element, each gated by Pm=<its map>:
a transition gated to another map can never be taken from this one, so it is neither a route nor a way back
(otherMapsTransitions), and the one gated to this very map is the element's route here, enabled; only the
destinations left beside it stay "ambiguous".
"""
import re
from collections import defaultdict

BUNDLE = 'aa/StandaloneWindows64/worldassets_assets_all.bundle'
ASSET = 'Assets/Content/World/world-graph.asset'
BORDER, CELL, INTERACTIVE = 2, 8, 32
WAYS = {0: 'right', 2: 'down', 4: 'left', 6: 'up'}
CENTRE = 280
# The suns and stars stepped on to pass, which the client draws when declared with type -1: 3507, 3518, 3519 and 3520-3522,
# one family. A cell passage with anything else on that cell (furniture, a workshop) is left alone.
SUNS = {3507, 3518, 3519, 3520, 3521, 3522}
USE_SKILL = 114  # TeleportManager.UseSkill: what every catalogue route is declared with
GENERIC_TYPE, STEPPED_TYPE = 0, -1


def read(streaming):
    """The graph's edges as (from map, to map, transitions); None for a client that does not ship it."""
    path = streaming / BUNDLE
    if not path.is_file():
        return None
    import UnityPy
    tree = UnityPy.load(str(path)).container[ASSET].deref().read_typetree()
    return [(edge['m_from']['m_mapId'], edge['m_to']['m_mapId'],
             [dict(type=t['m_type'], skill=t['m_skillId'], criterion=t['m_criterion'] or '', cell=t['m_cellId'],
                   element=t['m_id'], way=WAYS.get(t['m_direction'], '')) for t in edge['m_transitions']])
            for targets in tree['m_edges']['m_values'] for edge in targets['m_values']]


ATOM = re.compile(r'\s*Pm([=!])(\d+)\s*$')
NO_MAP = 0  # stands on no map at all: what a criterion gated to one map refuses


def on_map(criterion, map_id):
    """Whether a criterion lets through somebody standing on map_id, judged by its Pm terms alone: False when
    they shut this map out, True when they let it through, None when the other terms decide. & binds tighter
    than |, as the server's reader has it; a criterion that does not parse decides nothing."""
    tokens = [token for token in re.split(r'([()&|])', criterion or '') if token.strip()]
    at = 0

    def either():
        nonlocal at
        value = both()
        while at < len(tokens) and tokens[at] == '|':
            at += 1
            right = both()
            value = True if True in (value, right) else None if None in (value, right) else False
        return value

    def both():
        nonlocal at
        value = term()
        while at < len(tokens) and tokens[at] == '&':
            at += 1
            right = term()
            value = False if False in (value, right) else None if None in (value, right) else True
        return value

    def term():
        nonlocal at
        if at >= len(tokens):
            raise ValueError(criterion)
        token = tokens[at]
        at += 1
        if token == '(':
            value = either()
            if at >= len(tokens) or tokens[at] != ')':
                raise ValueError(criterion)
            at += 1
            return value
        if token in (')', '&', '|'):
            raise ValueError(criterion)
        atom = ATOM.match(token)
        if not atom:
            return None
        return (int(atom.group(2)) == map_id) == (atom.group(1) == '=')

    if not tokens:
        return None
    try:
        value = either()
        return value if at == len(tokens) else None
    except ValueError:
        return None


def neighbours(cell):
    """The four cells touching this one diagonally: the other half of a two-cell sun is one of them."""
    if (cell // 14) % 2 == 0:
        return {cell - 15, cell - 14, cell + 13, cell + 14}
    return {cell - 14, cell - 13, cell + 14, cell + 15}


def distance(a, b):
    """Steps between two cells of a map fourteen cells wide."""
    (ra, ca), (rb, cb) = divmod(a, 14), divmod(b, 14)
    xa, ya = ca + (ra + 1) // 2, ca - ra // 2
    xb, yb = cb + (rb + 1) // 2, cb - rb // 2
    return abs(xa - xb) + abs(ya - yb)


def floor_passages(edges, routes, walkable, maps):
    """The cells that send elsewhere with no element to show for it: stairs, holes and thresholds.

    What an element's route already does is left to it. The arrival is the free cell nearest the way back, or the middle of the map."""
    taken = {(row['sourceMapId'], row['sourceCellId']) for row in routes if row['enabled']}
    steps, back = defaultdict(set), {}
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] == CELL and t['cell'] >= 0:
                steps[source].add(t['cell'])
            if t['type'] != INTERACTIVE or t['element'] > 0:
                back.setdefault((source, target), t['cell'])
    found = {}
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] != CELL or t['cell'] < 0 or (source, t['cell']) in taken or source <= 0 or not {source, target} <= maps:
                continue
            free = [cell for cell in walkable.get(str(target), []) if cell not in steps[target]]
            to = back.get((target, source), CENTRE)
            row = dict(map=source, cell=t['cell'], toMap=target, toCell=min(free, key=lambda cell: (distance(cell, to), cell), default=to))
            if t['criterion']:
                row['criterion'] = t['criterion']
            found[(source, t['cell'], target)] = row
    return dict(passages=[found[key] for key in sorted(found)])


FROM_CELLS = re.compile(r'#?\(?((?:PC=\d+\|?)+)\)?')


def border_passages(edges, scrolls, maps):
    """The borders that lead somewhere else than the map the client's scrolls name, or only from some cells or to some players.

    scrolls: {map: {way: map}}. A criterion of nothing but cells (PC) is the stretch of border it is about."""
    back = {}
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] == BORDER:
                back.setdefault((source, target), t['cell'])
    found = {}
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] != BORDER or not t['way'] or not {source, target} <= maps:
                continue
            if not t['criterion'] and scrolls.get(source, {}).get(t['way']) == target:
                continue
            stretch = FROM_CELLS.fullmatch(t['criterion'])
            cells = [int(cell) for cell in re.findall(r'\d+', stretch[1])] if stretch else None
            landing = back.get((target, source))
            found[(source, t['way'], target, t['criterion'])] = dict(
                map=source, way=t['way'], cells=sorted(cells) if cells else None, criterion='' if stretch else t['criterion'], toMap=target,
                toCell=landing if landing is not None and landing >= 0 else None)
    return dict(borders=[found[key] for key in sorted(found)])


def teleports(edges, elements, walkable, maps, rooms, version):
    """The catalogue (schema 1, as TeleportManager imports it) of the graph's interactive and sun passages.

    elements: {map: [{e, c, g}]}, the client's own (imported/interactive_elements.json); walkable: {map: [cells]};
    maps: the ids of the client's maps; rooms: the dungeon rooms, where a new passage is not taken from the
    graph (the end of a fight moves between rooms)."""
    count = defaultdict(int)
    # A transition gated to another map (Pm) is that map's: from this one it is neither a route nor a way back.
    raw, edges = edges, []
    for source, target, transitions in raw:
        mine = [t for t in transitions if on_map(t['criterion'], source) is not False]
        count['otherMapsTransitions'] += sum(1 for t in transitions if t['type'] == INTERACTIVE) - \
            sum(1 for t in mine if t['type'] == INTERACTIVE)
        edges.append((source, target, mine))
    placed = {(int(key), element['e']): element for key, row in elements.items() for element in row}
    by_map = defaultdict(list)
    for (key, _), element in placed.items():
        by_map[key].append(element)
    # How each map is left for each other one: the cells of the elements that do it, or -1 - the cell of the
    # star that does it, behind them.
    back, steps = defaultdict(list), defaultdict(set)
    for source, target, transitions in edges:
        back[(source, target)] += [t['cell'] for t in transitions if t['type'] == INTERACTIVE]
    for source, target, transitions in edges:
        back[(source, target)] += [-1 - t['cell'] for t in transitions if t['type'] == CELL and t['cell'] >= 0]
        steps[source] |= {t['cell'] for t in transitions if t['type'] == CELL and t['cell'] >= 0}

    def halves(key, element):
        """The same picture touching the element with no passage of its own: the other half of its sun."""
        return [other for other in by_map[key] if other['g'] == element['g']
                and other['c'] in neighbours(element['c']) and other['c'] not in steps[key]]

    stepped = defaultdict(set)  # map -> the cells that send elsewhere
    for key, cells in steps.items():
        stepped[key] |= cells
        for element in by_map[key]:
            if element['c'] in cells:
                stepped[key] |= {other['c'] for other in halves(key, element)}

    def arrival(target, cells):
        """Where one comes out: at the way back, on the free cell nearest the star, or in the middle where nothing leads back."""
        if cells and cells[0] >= 0:
            return cells[0]
        star = -1 - cells[0] if cells else CENTRE
        free = [cell for cell in walkable.get(str(target), []) if cell not in stepped[target]]
        return min(free, key=lambda cell: (distance(cell, star), cell)) if free else star

    source_version = f'WorldGraph-{version}'

    def route(source, element, target, cell, kind, criterion, confidence, enabled=True, **extra):
        return dict(sourceMapId=source, elementId=element['e'], sourceCellId=element['c'], gfxId=element['g'],
                    interactiveType=STEPPED_TYPE if element['g'] in SUNS else kind, typeSource=source_version, skillId=USE_SKILL, destinationMapId=target,
                    destinationCellId=cell, sourceVersion=source_version, confidence=confidence, enabled=enabled,
                    criterion=criterion, **extra)

    # Each used element's destinations, in the graph's order, each with its criteria and the client's skill, and
    # whether its criteria let through only who stands on this very map (Pm=<source>).
    ways = defaultdict(dict)
    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] == INTERACTIVE and t['element'] > 0:
                way = ways[(source, t['element'])].setdefault(target, dict(criteria=[], skill=t['skill'], cell=t['cell'],
                                                                           own=True))
                if t['criterion'] not in way['criteria']:
                    way['criteria'].append(t['criterion'])
                way['own'] = way['own'] and on_map(t['criterion'], NO_MAP) is False

    routes, seen = [], set()
    for (source, element_id), destinations in ways.items():
        element = placed.get((source, element_id))
        if source not in maps or element is None:
            continue
        seen.add((source, element_id))
        # Of several destinations, the one gated to this map is the element's route here.
        own = [target for target, way in destinations.items() if way['own']]
        # Several transitions to one map: any of them lets one through.
        asked = {target: '' if '' in way['criteria'] else way['criteria'][0] if len(way['criteria']) == 1
                 else '|'.join(f'({c})' for c in way['criteria']) for target, way in destinations.items() if target in maps}
        told_apart = not own and len(set(asked.values())) == len(asked)
        for target, criterion in asked.items():
            way = destinations[target]
            extra = dict(graphSkillId=way['skill'])
            if way['cell'] != element['c']:
                extra['graphCellId'] = way['cell']
            cells = back.get((target, source))
            if len(asked) > 1 and own != [target] and not told_apart:
                count['ambiguous'] += 1
                routes.append(route(source, element, target, arrival(target, cells) if cells else -1, GENERIC_TYPE,
                                    criterion, 'ambiguous', enabled=False, **extra))
            elif source in rooms and not criterion and not (cells and cells[0] >= 0):
                count['oneWayInDungeons'] += 1
            else:
                routes.append(route(source, element, target, arrival(target, cells), GENERIC_TYPE, criterion,
                                    'reverse-element-approx' if cells else 'middle-of-the-map', **extra))
                count['enabledRoutes'] += 1

    for source, target, transitions in edges:
        for t in transitions:
            if t['type'] != CELL or t['cell'] < 0:
                continue
            here = sorted((element for element in by_map[source] if element['c'] == t['cell'] and element['g'] in SUNS),
                          key=lambda element: element['e'])
            if source not in maps or target not in maps or not here:
                continue
            cells = back.get((target, source))
            if source in rooms or t['criterion']:
                count['cell passage with a criterion or in a dungeon'] += 1
            else:
                for element in [here[0]] + halves(source, here[0]):
                    if (source, element['e']) not in seen:
                        seen.add((source, element['e']))
                        routes.append(route(source, element, target, arrival(target, cells), STEPPED_TYPE, '',
                                            'cell-transition-approx' if cells else 'middle-of-the-map'))
                        count['enabledRoutes'] += 1

    # Of one element's, the one that asks for nothing goes last: the first that lets one through leads.
    routes.sort(key=lambda row: (row['sourceMapId'], row['elementId'], not row['criterion'], row['destinationMapId']))
    return {
        'schemaVersion': 1,
        'generatedFor': f'Dofus-{version}',
        'source': f'client {version} {BUNDLE}: {ASSET}',
        '_comment': [
            'Made by tools/importer/world_graph.py from the client\'s own world graph. destinationCellId is approximate:',
            'reverse-element-approx, the cell of the element (or the free cell nearest the star) leading back;',
            'cell-transition-approx, a sun stepped on, the same; middle-of-the-map, where nothing leads back.',
            'An element may have several destinations: the first whose criterion holds is the one. ambiguous: their',
            'criteria do not tell them apart; switched off. criterion is the client\'s, as it writes it.',
            'Pm is the map the player stands on: a transition gated to another map is left out (otherMapsTransitions),',
            'and of an element\'s destinations the one gated to its own map is enabled, the rest stay ambiguous.',
            'graphSkillId is the client\'s skill; graphCellId the graph\'s cell where it is not the element\'s.'],
        'graphEdges': len(raw),
        'graphTransitions': sum(len(transitions) for _, _, transitions in raw),
        'interactiveTransitions': sum(1 for _, _, transitions in raw for t in transitions if t['type'] == INTERACTIVE),
        **{key: count[key] for key in ('oneWayInDungeons', 'ambiguous', 'otherMapsTransitions', 'enabledRoutes')},
        'arrivalCellIsApproximate': True,
        'routes': routes,
    }
