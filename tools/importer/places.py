"""What stands where: worked out from the client's maps, hints and tables.

A map tells which elements it has and with which drawing, never what they are: the server says that. The client's other
tables know a good deal of it, though. The hints put a marketplace, a workshop or a kart on a map; a subarea lists what is
gathered in it; a skill names what it gathers or makes. Each function here crosses them for one kind of thing, and says
the rule it follows. What no rule reaches is written by hand in content/.
"""
import re
from collections import Counter, defaultdict

import numpy as np

from client_tables import growth

MARKETS, WORKSHOPS, MISCELLANEOUS, TRANSPORTS = 2, 3, 4, 9  # the hints' categories
FISHERMAN = 36


class World:
    """The client's maps as the rules below look at them."""

    def __init__(self, tables, text, assets):
        self.tables, self.text, self.maps = tables, text, {int(key): row for key, row in assets['maps'].items()}
        self.info, self.subareas = tables('mapsinformation'), tables('subareas')
        self.elements = {key: row['elements'] for key, row in self.maps.items()}
        self.holding = defaultdict(set)  # drawing -> the maps that have it as an element
        for key, row in self.elements.items():
            for element in row:
                self.holding[element['g']].add(key)
        self.moving = set().union(*(row['moving'] for row in self.maps.values()))  # the drawings of the elements with animations
        self.drawn = defaultdict(lambda: defaultdict(set))  # drawing -> each of its elements -> its maps: neighbours share those at the edge
        for key, row in self.elements.items():
            for element in row:
                self.drawn[element['g']][element['e']].add(key)
        self.together = defaultdict(list)  # (x, y, subarea) -> its maps: a street and the insides of its houses
        for key, row in self.info.items():
            if key in self.maps:
                self.together[(row['posX'], row['posY'], row['subAreaId'])].append(key)

    def said(self, row, field='nameId'):
        return self.text.get(int(row[field]), '')

    def subarea(self, key):
        return self.info[key]['subAreaId'] if key in self.info else 0

    def area(self, key):
        return self.subareas.get(self.subarea(key), {}).get('areaId')

    def only_at(self, maps):
        """How many elements each drawing has, of those found at these maps and nowhere else."""
        return {drawing: len(elements) for drawing, elements in self.drawn.items() if drawing and all(own & maps for own in elements.values())}

    def beside(self, key):
        """The maps at the same place as this one, itself first."""
        row = self.info[key]
        return [key] + [other for other in self.together[(row['posX'], row['posY'], row['subAreaId'])] if other != key]

    def hints(self, *categories):
        return [(key, row) for key, row in sorted(self.tables('hints').items()) if row['categoryId'] in categories and row['mapId'] in self.maps]


# ── Riding ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

RIDDEN = {97, 196, 207, 331, 332, 333}


def look_of(text):
    """(bones, {number: colour}, scale) of a look as the client writes it: {639||1=16772045,2=#ffa11f|120}."""
    bones, _, colours, scale = (text.strip('{}').split('|') + [''] * 3)[:4]
    painted = {}
    for entry in filter(None, colours.split(',')):
        number, _, colour = entry.partition('=')
        painted[int(number)] = int(colour[1:], 16) if colour.startswith('#') else int(colour)
    return int(bones), painted, int(scale.split(',')[0] or 0)


def mounts(world, french, picture):
    """Each item that is ridden, with its species' skeleton and its colours.

    The client's mounts name an item (their certificate) and a look; the newer items share the mount's name. Of the colours
    the table lacks, each has a character of its own to decorate stables («Muldo ambre», always in French), and a mount
    «of two colours» has both. picture(icon, colours) tells which of the two covers more: legs and mane take that one."""
    def packed(painted):
        return [number << 24 | colour for number, colour in sorted(painted.items())]

    items = world.tables('items')
    ridden = {key: row for key, row in items.items() if row['typeId'] in RIDDEN}
    named, result, species = {}, {}, {}
    for key, row in sorted(world.tables('mounts').items()):
        bones, painted, scale = look_of(row['look'])
        entry = dict(b=bones, c=packed(painted), s=scale, m=key)
        named.setdefault(world.said(row).lower(), entry)
        if row['certificateId']:
            result[row['certificateId']] = entry
    for key, row in ridden.items():
        if key not in result and (entry := named.get(world.said(row).lower())):
            result[key] = entry
    decoration = {}
    for row in world.tables('npcs').values():
        found = re.fullmatch(r'\[!\] PNJ décor - (\w+) (.+)', french.get(int(row['nameId']), ''))
        if found and ' et ' not in found[2]:
            decoration[(found[1].lower(), found[2].lower())] = look_of(row['look'])
    for key, row in ridden.items():
        kind, _, colours = french.get(int(row['nameId']), '').lower().partition(' ')
        both = [decoration.get((kind, colour)) for colour in colours.split(' et ')]
        if key in result or not all(both):
            continue
        shades = [painted[1] for _, painted, _ in both]
        if len(shades) == 2:
            shades = picture(row['iconId'], shades)
        bones, _, scale = both[0]
        species.setdefault(kind, (bones, scale))
        result[key] = dict(b=bones, c=packed({1: shades[0], 2: shades[-1], 3: shades[0]}), s=scale)
    return dict(sorted(result.items()))


def pets(world):
    """How a pet grows: the experience of each level, and what its characteristics gain."""
    kind = world.tables('evolutiveitemtypes')[1]
    return dict(type={name: kind[name] for name in ('maxLevel', 'experienceBoost', 'experienceByLevel')}, pets=growth(world.tables, 1))


# ── Arenas and stagings ────────────────────────────────────────────────────────────────────────────────────────────────

KOLOSSIUM = (885, 1122, 1123)  # the subareas of the duels, of the teams and of the training
RAIDS = (102, 103)  # the areas of the guild raids
OSAVORA = {'Naissance', 'Chasse', 'Repos'}
# What the Santuario's pedestals hold, by its drawing on the last guardian's map.
PEDESTALS = {143027: 'fils', 143028: 'arakne', 143029: 'bague', 143030: 'kamas', 143031: 'regle', 143032: 'crayon', 143033: 'bougie',
             56837: 'lanterne'}


def kolossium(world):
    return dict(maps=[dict(id=key, subarea=world.subarea(key), name=world.said(world.info[key]), red=row['red'], blue=row['blue'])
                       for key, row in sorted(world.maps.items()) if world.subarea(key) in KOLOSSIUM and row['red'] and row['blue']])


def osavora_seasons(world):
    """The maps whose stagings are named after the three seasons."""
    return dict(maps={key: {name: number for number, name in row['stagings'] if name in OSAVORA} for key, row in sorted(world.maps.items())
                      if OSAVORA <= {name for _, name in row['stagings']}})


def raid_stagings(world, read):
    """The guild raids' maps: what they play, what those sequences move, the pedestals' objects and who stands where.

    read(map): that map's row, for the one that has all the objects."""
    maps = {key: row for key, row in sorted(world.maps.items()) if world.area(key) in RAIDS}
    objects = {}
    for key, row in maps.items():
        if len(PEDESTALS.keys() & row['drawn'].keys()) == len(PEDESTALS):
            scene = read(key)
            refs = {ref['rid']: ref.get('data') or {} for ref in scene['references']['RefIds']}
            seen = sorted([PEDESTALS[refs[ref['rid']]['gfxId']], entry['cellId']] for entry in scene['middlegroundMapElements']
                          for ref in entry['mapElements'] if refs[ref['rid']].get('gfxId') in PEDESTALS)
            if len(seen) == len(PEDESTALS):  # elsewhere each pedestal has all of them, one over another
                objects[key] = seen
    return dict(maps={key: sorted(map(list, row['stagings'])) for key, row in maps.items() if row['stagings']},
                elements={key: sorted(map(list, set(row['named']))) for key, row in maps.items() if row['named']},
                objects=objects,
                placement={key: [row['red'], row['blue']] for key, row in maps.items() if row['red'] or row['blue']})


# ── Going around ───────────────────────────────────────────────────────────────────────────────────────────────────────

# Each city's drawing, what it is reached by zaapi without having one, and what has to have it.
ZAAPIS = {'bonta': (70521, {MARKETS, WORKSHOPS}, {MISCELLANEOUS, TRANSPORTS}),
          'brakmar': (304418, {MARKETS, WORKSHOPS}, {MISCELLANEOUS, TRANSPORTS}),
          'sufokia': (34925, set(), {TRANSPORTS}),
          'frigost': (70914, set(), {MARKETS, WORKSHOPS, MISCELLANEOUS, TRANSPORTS})}


def zaapis(world):
    """A city's zaapis lead to its marketplaces and workshops, and to its other places of note that have a zaapi.
    Sufokia's are quays, and lead to quays."""
    result = {}
    for city, (drawing, anywhere, with_one) in ZAAPIS.items():
        having = world.holding[drawing]
        areas = {world.area(key) for key in having}
        stops = {row['mapId'] for _, row in world.hints(*anywhere, *with_one)
                 if row['mapId'] in having or (row['categoryId'] in anywhere and world.area(row['mapId']) in areas)}
        result[city] = dict(gfx=drawing, stops=[dict(map=key, subarea=world.subarea(key)) for key in sorted(stops)])
    return result


KART_COST = 100  # «Pour 100 kamas, ...», says the driver


def transports(world):
    """The karts of route 666: the stops share a hint's name, and the vehicle is the drawing found at no other place."""
    stops = defaultdict(list)
    for key, row in world.hints(TRANSPORTS):
        stops[world.said(row)].append((key, row['mapId']))
    networks = []
    for name, places in sorted(stops.items()):
        maps = {place for _, place in places}
        only = world.only_at(maps)
        vehicles = {place: next((element for element in world.elements[place] if only.get(element['g'], 0) > 1), None) for place in maps}
        if len(maps) < 5 or not all(vehicles.values()):
            continue
        networks.append(dict(name=name, cost=KART_COST, stops=[
            dict(map=place, element=vehicles[place]['e'], cell=vehicles[place]['c'], gfx=vehicles[place]['g'], subarea=world.subarea(place))
            for _, place in places]))
    return dict(networks=networks)


# ── Buying and making ──────────────────────────────────────────────────────────────────────────────────────────────────

# Each marketplace of the client's auctionhouses: its counters' type, and the item types it takes. Resources, consumables
# and cosmetics are a category of item types each; equipment is what remains of its own.
MARKET_KINDS = {1261: 313, 1262: 314, 1263: 315, 1264: 318, 1265: 319, 1266: 320, 1267: 381}
RUNES, CREATURES, SOULS = (26, 78, 189, 211, 233, 258), (18, 99, 121, 197, 206, 209, 301, 323, 326, 331, 332, 333), (83, 259, 327, 328)
CATEGORIES = {1261: 2, 1262: 0, 1263: 1, 1267: 5}
BROWSE = 355
# What stands by a marketplace's hint and by no other place's, and is no counter to look at: a counter is a blackboard.
NO_COUNTER = {2097, 32867, 36262, 37037, 69766, 70170, 259769, 259773, 259880, 304398}


def marketplaces(world):
    """The counters: the hint names the marketplace and its map, and the counter is the drawing found only by such hints."""
    given = {1264: RUNES, 1265: CREATURES, 1266: SOULS}
    taken = {kind for kinds in given.values() for kind in kinds}
    used = {row['typeId'] for row in world.tables('items').values()}
    names = {world.said(world.tables('interactives')[kind]): market for market, kind in MARKET_KINDS.items()}
    types = world.tables('itemtypes')
    markets = {}
    for market, row in sorted(world.tables('auctionhouses').items()):
        accepted = given.get(market) or [key for key, kind in sorted(types.items())
                                         if kind['categoryId'] == CATEGORIES[market] and key not in taken and key in used]
        markets[market] = dict(type=MARKET_KINDS[market], name=world.said(world.tables('interactives')[MARKET_KINDS[market]]),
                               lots=row['allowedQuantities'], itemTypes=list(accepted))
    hints = [(names[world.said(row)], row['mapId']) for _, row in world.hints(MARKETS) if world.said(row) in names]
    near = {place: world.beside(place) for _, place in hints}
    of_markets = world.only_at({key for maps in near.values() for key in maps})
    counters = {}
    for market, place in hints:
        found = [(key != place, of_markets[element['g']], element['e'], key, element['g']) for key in near[place]
                 for element in world.elements[key] if element['g'] in of_markets and element['g'] not in NO_COUNTER and element['e'] not in counters]
        if not found:
            continue
        counters[min(found)[2]] = market
    return dict(skill=BROWSE, marketplaces=markets, counters=counters)


# ── Gathering ──────────────────────────────────────────────────────────────────────────────────────────────────────────

ALIKE = 0.55  # how much a drawing's subareas and an item's have to coincide
WATERS = (1018, 1021, 1839)  # the fishing spots' drawings: fresh water, the coast and the open sea


def resources(world, french):
    """What each drawing gives when it is gathered.

    A subarea lists what is gathered in it, and a skill names the item it gathers. A tree of ash is then the drawing found
    in the subareas that list ash and in few others. A fishing spot is the exception: one drawing serves for a whole kind of
    water, so its spots are shared out among the fish the subarea lists, each spot always the same one: which spot had which
    fish is something no client says, and the sharing out is Vulbis's own. What this misses is in content/ by drawing."""
    items, skills = world.tables('items'), world.tables('skills')
    types = {}
    for key, row in sorted(world.tables('interactives').items()):
        types.setdefault(french.get(int(row['nameId']), '').lower(), key)

    def kind(item):
        name = french.get(int(items[item]['nameId']), '').lower()
        return types.get(name) or types.get(re.sub(r"^(bois|graine) (de |d')", '', name))

    gathered = {}
    for key, row in sorted(skills.items()):
        item = row['gatheredRessourceItem']
        if item in items and kind(item):
            gathered.setdefault(item, dict(type=kind(item), skill=key, job=row['parentJobId'], item=item, level=row['levelMin']))
    listed = defaultdict(set)
    for key, row in world.subareas.items():
        for item in row['harvestables']:
            if item in gathered:
                listed[item].add(key)
    around = {}
    for drawing in world.moving & world.drawn.keys():
        if len(world.drawn[drawing]) >= 10:
            around[drawing] = {world.subarea(key) for maps in world.drawn[drawing].values() for key in maps} - {0}
    fish = {item for item in listed if gathered[item]['job'] == FISHERMAN}
    ranked = sorted(((2 * len(places & around[drawing]) / (len(places) + len(around[drawing])), len(world.drawn[drawing]), drawing, item)
                     for item, places in listed.items() for drawing in around if drawing not in WATERS), reverse=True)
    drawings = {}
    for alike, _, drawing, item in ranked:
        if alike >= ALIKE:
            drawings.setdefault(drawing, item)
    # A fish without a drawing of its own lives in the water that reaches most of its subareas, and of those, in the rarest.
    waters = defaultdict(list)
    for item in sorted(fish - set(drawings.values())):
        water = max(WATERS, key=lambda drawing: (len(listed[item] & around[drawing]) / len(listed[item]), -len(around[drawing])))
        waters[water].append(item)
    spots = defaultdict(dict)
    for water, kinds in waters.items():
        for element, maps in world.drawn[water].items():
            here = [item for item in kinds if any(world.subarea(key) in listed[item] for key in maps)]
            for key in maps:
                spots[key][element] = gathered[(here or [min(kinds, key=lambda item: gathered[item]['level'])])[element * 2654435761 % 2 ** 32 % max(len(here), 1)]]
    return dict(drawings={drawing: gathered[item] for drawing, item in sorted(drawings.items())},
                elements={key: dict(sorted(row.items())) for key, row in sorted(spots.items())})


# ── Guild raids ────────────────────────────────────────────────────────────────────────────────────────────────────────

RAID_EXPERIENCE = 2_500_000  # what a ratio of one is worth


def guild_raids(world, french):
    """The guild raids' tables, and what each goal's name asks for: whom to beat, how much damage, which floor it opens."""
    names = defaultdict(list)
    for key, row in sorted(world.tables('monsters').items()):
        name = french.get(int(row['nameId']), '')
        if len(name) > 5:
            names[name.lower()].append(key)
    named = re.compile(r'(?<!\w)(' + '|'.join(re.escape(name) for name in sorted(names, key=len, reverse=True)) + r')(?!\w)')

    def goal(row):
        told = french.get(int(row['nameId']), '')
        floors, damage = re.findall(r"étage -(\d+)", told), re.search(r'([\d\s.\u00a0\u202f]+) (?:points )?de d(?:ommages|égâts)', told)
        found = named.search(told.lower())
        return dict(id=row['id'], raidId=row['raidId'], name=world.said(row), value=row['value'], requisiteForDisplay=row['requisiteForDisplay'],
                    impactProgress=bool(row['impactProgress']), score=row['score'], monsters=names[found[1]] if found else [],
                    unlocksFloor=int(floors[-1]) if floors else 0, damage=int(re.sub(r'\D', '', damage[1])) if damage else 0)

    def items(rows, key):
        return [dict(id=row[key], quantity=row['quantity']) for row in rows]

    table = lambda name: [row for _, row in sorted(world.tables(name).items())]
    return dict(
        raids=[dict(id=row['id'], name=world.said(row), description=world.said(row, 'descriptionId'), durationMinutes=row['duration'],
                    playerHealth=row['playerHealth'], minPlayers=row['minPlayers'], maxPlayers=row['maxPlayers'], groups=row['groups'],
                    goals=row['goals'], variables=row['variables'], maxScore=row['maxScore'], price=row['price'], canFinish=bool(row['canFinish']),
                    canRestart=bool(row['canRestart']), type=row['type']) for row in table('guildraids')],
        groups=[dict(id=row['id'], raidId=row['raidId'], name=world.said(row), minPlayers=row['minPlayers'], maxPlayers=row['maxPlayers'])
                for row in table('guildraidsgroups')],
        goals=[goal(row) for row in table('guildraidsgoals')],
        rewards=[dict(id=row['id'], raidId=row['raidId'], order=row['order'], score=row['score'], kamas=0,
                      experience=round(row['experienceRatio'] * RAID_EXPERIENCE), items=items(row['rewards'], 'gid')) for row in table('guildraidsrewards')],
        ladderRewards=[dict(id=row['id'], raidId=row['raidId'], order=row['order'], positions=row['position'], percentage=row['percentage'],
                            ornaments=row['ornaments'], titles=row['titles'], guildExperience=row['guildExperience'],
                            items=items(row['items'], 'objectId')) for row in table('guildraidsladdersrewards')])


# ── Fight maps ─────────────────────────────────────────────────────────────────────────────────────────────────────────

ARENA, RAID_ARENA, RAID_ZONE = 69262589, 69393661, 1 << 28  # an arena's flags, an instance's, and the one that only tells a raid's zone
COPIED = 0.7  # the least likeness of a room copied from another dungeon's
OF_A_FAMILY, OWN, FOREIGN = 0.5, 0.05, 0.1  # the least likeness of two arenas of a family, of a map to its subarea's and to another's


def open_world_arenas(world):
    """Which arenas a map outdoors fights on when its subarea does not say: the ones drawn most like it.

    Likeness is what two maps share of all that is drawn on either, counting repetitions. The arenas of a subarea that are
    alike are a family. A subarea without arenas takes the family most of its maps are likest to; and where it has some,
    but none near a map's own number, that map takes the family it is likest to."""
    def scenery(key):
        return {drawing: times for drawing, times in world.maps[key]['drawn'].items() if drawing}

    arenas, holding, size = defaultdict(list), defaultdict(list), {}
    for key, row in world.info.items():
        if key in world.maps and row['m_flags'] & ~RAID_ZONE == ARENA and (row['posX'], row['posY']) == (0, 0) and len(world.maps[key]['walk']) >= 40:
            arenas[row['subAreaId']].append(key)
            size[key] = sum(scenery(key).values())
            for drawing, times in scenery(key).items():
                holding[drawing].append((key, times))

    number = {arena: at for at, arena in enumerate(sorted(size))}
    order, sizes = sorted(size), np.array([size[arena] for arena in sorted(size)], float)
    held = {drawing: (np.array([number[arena] for arena, _ in row]), np.array([times for _, times in row])) for drawing, row in holding.items()}

    def likeness(key):
        shared, own = np.zeros(len(order)), scenery(key)
        for drawing, times in own.items():
            if drawing in held:
                which, others = held[drawing]
                shared[which] += np.minimum(times, others)
        value = shared / (sum(own.values()) + sizes - shared)
        return {order[at]: value[at] for at in np.flatnonzero(shared)}

    families = {}
    for subarea, group in arenas.items():
        for arena in group:
            alike = likeness(arena)
            families[arena] = tuple(sorted(other for other in group if other == arena or alike.get(other, 0) >= OF_A_FAMILY))
    rooms = {key for row in world.tables('dungeons').values() for key in row['mapIds']}
    outdoors = defaultdict(list)
    for key, row in sorted(world.info.items()):
        if key in world.maps and row['worldMap'] > 0 and key not in rooms and row['subAreaId'] in world.subareas:
            outdoors[row['subAreaId']].append(key)
    pools, single = [], defaultdict(list)
    for subarea, maps in sorted(outdoors.items()):
        own = arenas.get(subarea)
        if own is None:
            row = world.subareas.get(subarea)
            if not row or not (row['monsters'] or row['harvestables']):
                continue
            votes = defaultdict(list)
            for key in maps:
                alike = likeness(key)
                if alike:
                    best = max(sorted(alike), key=alike.get)
                    votes[families[best]].append(alike[best])
            if votes:
                pools.append(dict(subArea=subarea, arenas=max(sorted(votes), key=lambda family: (len(votes[family]), sum(votes[family])))))
        else:
            blocks = {arena >> 16 for arena in own}
            for key in maps:
                if key >> 16 in blocks:
                    continue
                alike = likeness(key)
                near = {arena: value for arena, value in alike.items() if arena in own}
                if near and max(near.values()) >= OWN:
                    single[families[max(sorted(near), key=near.get)]].append(key)
                elif alike and max(alike.values()) >= FOREIGN:
                    single[families[max(sorted(alike), key=alike.get)]].append(key)
    return dict(subareas=pools, maps=[dict(arenas=family, maps=maps) for family, maps in sorted(single.items())])


def boards(world):
    """The board each dungeon room is fought on: {room, board, how, red, blue}.

    A board is an arena of the room's subarea, or the one beside the room, four or six ids on. Of several it is the one with
    the room's own cells, or its name, or most of its cells, or that drawn most like it. A room with
    none, drawn as another dungeon's is, is fought where that one is."""
    def cells(key):
        return frozenset(world.maps[key]['red']), frozenset(world.maps[key]['blue'])

    def share(one, other):
        together, either = sum((one & other).values()), sum((one | other).values())
        return together / either if either else 0

    def common(one, other):
        mine = one[0] | one[1]
        return (len(one[0] & other[0]) + len(one[1] & other[1])) / len(mine) if mine else 0

    drawn = {key: Counter({drawing: times for drawing, times in row['drawn'].items() if drawing}) for key, row in world.maps.items()}
    rooms = sorted({room for row in world.tables('dungeons').values() for room in row['mapIds'] if room in world.maps and room in world.info})
    inside, marked = set(rooms), {key for key in world.maps if all(cells(key)) and key in world.info}
    here = defaultdict(list)
    for key in sorted(marked - inside):
        if world.info[key]['m_flags'] & ~RAID_ZONE in (ARENA, RAID_ARENA):
            here[world.subarea(key)].append(key)
    boards_there = {key for group in here.values() for key in group}
    found = {}
    for room in rooms:
        near, own, name = here[world.subarea(room)], cells(room), world.said(world.info[room])
        same = [key for key in near if all(own) and cells(key) == own]
        named = [key for key in near if name and world.said(world.info[key]) == name]
        most = [key for key in near if common(own, cells(key)) >= 0.75]
        near = near or [key for key in (room + 4, room + 6) if key in boards_there]
        likeness = {key: share(drawn[room], drawn[key]) for key in near}
        beside = [key for key in (room + 4, room + 6) if key in near and likeness[key] >= 0.75 * max(likeness.values())]
        for how, chosen in (('cells', same), ('name', named), ('most', most), ('beside', beside)):
            if len(chosen) == 1:
                found[room] = chosen[0], how
                break
        else:
            if near:
                found[room] = max(near, key=lambda key: (likeness[key], common(own, cells(key)), -key)), 'drawing'
    for room in sorted(set(rooms) - found.keys()):
        likest, alike = max((share(drawn[room], drawn[other]), -other) for other in rooms if found.get(other, (0, 'copy'))[1] != 'copy')
        if likest >= COPIED:
            found[room] = found[-alike][0], 'copy'
    return dict(rooms=[dict(room=room, board=board, how=how, red=sorted(world.maps[board]['red']), blue=sorted(world.maps[board]['blue']))
                       for room, (board, how) in sorted(found.items())])


VESTIGE = 74685  # what a map draws where an anomaly can open


def anomalies(world):
    """Where the temporal anomalies can open: one for each subarea that has a vestige out of doors."""
    found = {}
    for key in sorted(world.holding[VESTIGE]):
        row = world.info[key]
        if row['worldMap'] > 0:
            found.setdefault(row['subAreaId'], dict(map=key, subarea=row['subAreaId'], level=world.subareas[row['subAreaId']]['level']))
    return dict(anomalies=[found[subarea] for subarea in sorted(found)])


# ── Treasure hunts ─────────────────────────────────────────────────────────────────────────────────────────────────────

def hunt_landmarks(world, drawings):
    """The landmarks a treasure hunt can name on each map outdoors: the ones drawn on it (content/hunts/landmarks.json)."""
    drawn = {drawing: int(landmark) for landmark, group in drawings.items() for drawing in group}
    seen = {key: sorted({drawn[drawing] for drawing in drawn.keys() & row['drawn'].keys()}) for key, row in sorted(world.maps.items())
            if key in world.info and world.info[key]['worldMap'] > 0}
    return dict(maps={key: found for key, found in seen.items() if found})


# ── Houses ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

LARGEST_HOUSE = 15  # rooms: the Lakeside Palace's, as its model says


def houses(world, edges, choices):
    """The house doors of the streets, the inside and the model each is given, and the way out of every inside.

    A house is a set of rooms the client's graph joins, with a chest in one of them -- or, where a place has none, any set
    of rooms. Its hall is the room with a way out no passage of the graph uses. How the doors share them is ours
    (content/interactives/houses.json): the inside the graph lets out at the door's map first, then the one at the door's own position first, then the least used, in order; and of
    the place's models the ones with the nearest number of rooms, in turns."""
    doors, chests, real = set(choices['doors']), set(choices['chests']), set(choices['insideDoors'])
    ways_out = real | set(choices['stars'])
    indoors = {key for key, row in world.info.items() if key in world.maps and row['worldMap'] <= 0}
    indoors |= {key for place in choices['places'] for key in place.get('indoors', ())}
    joined, used, street = defaultdict(set), defaultdict(set), defaultdict(set)
    for origin, target, transitions in edges:
        if origin in indoors and target not in indoors:
            street[origin].add(target)
            continue
        used[origin] |= {transition['element'] for transition in transitions if transition['type'] == 32}
        used[origin] |= {-transition['cell'] - 1 for transition in transitions if transition['type'] == 8}
        if origin in indoors and world.subarea(origin) == world.subarea(target):
            joined[origin].add(target)
            joined[target].add(origin)
    insides, seen = defaultdict(list), set()
    for key in sorted(indoors):
        if key in seen:
            continue
        rooms, left = {key}, [key]
        while left:
            for other in joined[left.pop()] - rooms:
                rooms.add(other)
                left.append(other)
        seen |= rooms
        if len(rooms) > LARGEST_HOUSE:
            continue
        ways = [(element['g'] not in real, -len(chests & world.maps[room]['drawn'].keys()), room, element['e'], element['c'], element['g'])
                for room in rooms for element in world.maps[room]['elements']
                if element['g'] in ways_out and element['e'] not in used[room] and -element['c'] - 1 not in used[room]]
        if ways:
            _, _, hall, element, cell, drawing = min(ways)
            insides[world.subarea(key)].append(dict(hall=hall, rooms=sorted(rooms - {hall}), street=set().union(*(street[room] for room in rooms)), chest=any(chests & world.maps[room]['drawn'].keys() for room in rooms),
                                                    exit=dict(element=element, cell=cell, drawing=drawing, door=drawing in real)))
    models, result, exits, rooms = world.tables('houses'), [], {}, {}
    for place in choices['places']:
        here = [inside for subarea in place['insides'] for inside in insides[subarea]]
        here = [inside for inside in here if inside['chest']] or here
        times, given = Counter(), Counter()
        for key in sorted(key for key, row in world.info.items() if key in world.maps and row['subAreaId'] in place['streets'] and key not in indoors):
            at = world.info[key]
            for element in sorted(world.maps[key]['elements'], key=lambda element: element['e']):
                if element['g'] not in doors or not here:
                    continue
                known = next((door for door in result if door['element'] == element['e']), None)
                if known:
                    result.append(dict(known, map=key, cell=element['c']))
                    continue
                inside = min(here, key=lambda inside: (key not in inside['street'], (world.info[inside['hall']]['posX'], world.info[inside['hall']]['posY']) != (at['posX'], at['posY']),
                                                       times[inside['hall']], inside['hall']))
                hall, size = inside['hall'], len(inside['rooms']) + 1
                times[hall] += 1
                model = min(place['models'], key=lambda model: (abs(models[model]['roomCount'] - size), given[model], model))
                given[model] += 1
                result.append(dict(map=key, element=element['e'], cell=element['c'], drawing=element['g'], inside=hall, model=model, name=world.said(models[model]),
                                   price=models[model]['defaultPrice'], rooms=models[model]['roomCount'], copies=place['copies']))
                exits[hall] = inside['exit']
                if inside['rooms']:
                    rooms[hall] = inside['rooms']
    return dict(doors=result, exits=dict(sorted(exits.items())), rooms=dict(sorted(rooms.items())))
