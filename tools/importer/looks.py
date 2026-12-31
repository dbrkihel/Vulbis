"""What each item that is worn looks like, worked out from the client's pictures.

The client has the look of a hat as a texture (Characters/Skins) and of a pet as a skeleton (Characters/Bones), and no table
that says which item wears which: the server sends that. Two things in the client tell it:

- the item's icon is drawn in the colours of its texture, and a texture names the parts it dresses, so a hat is only
  looked for among the hats;
- items and looks were made side by side: the next item usually wears the next texture, with a jump now and then.

So the items of one kind, in the order they were made, are a path through the looks of that kind, also in order, and the
path taken is the one that agrees best with both (match). It is a guess, and mistakes are possible: what a person sees
wrong is put right in content/items/looks.json, which wins.
"""
import re
from collections import defaultdict
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

from client_assets import WORKERS, reads

LEVELS = (6, 14, 24)  # of each of red, green and blue: coarse forgives a shade, fine tells variants apart
COLOURS = 30          # what the likeness of the colours weighs against the order
STEP, JUMP = 0.4, 3.5  # what each look skipped costs, and the most a jump costs
NEIGHBOURS, SAME_TIME, ELSEWHERE = 9, 250, 3  # the items around a living object, and how far from their textures its own are,
# and what looking further must win for each picture

# The item types that dress a character, by the parts their textures name.
DRESSED = {
    'hat': ((16, 246), ('Chapeau', 'ChapeauB', 'MasqueB', 'Bandeau')),
    'cape': ((17, 247), ('Cape', 'CapeBas', 'Sac')),
    'shield': ((82, 248), ('Bouclier',)),
    'costume': ((199,), ('Abdomen', 'Cole', 'PiedD')),
    'wings': ((300,), ('AileD', 'AileG')),
    'shoulders': ((299,), ('EpauletteD', 'EpauletteG')),
}
PETSMOUNT = 121
PETS, PETSMOUNTS, HARNESSES = (18, 249), (PETSMOUNT, 250), (324,)
EQUIPMENT = (16, 17, 82)
CEREMONIAL_WEAPON = 251
# A ceremonial weapon's icon is numbered as those of the type it looks like (6075: a sword's), and the client has a slot of
# its own for each of those types.
WEAPON_SLOTS = {2: 13, 3: 14, 4: 15, 5: 16, 22: 17, 19: 18, 183: 19, 7: 20, 8: 21, 6: 22}
SWORD = 6
# A living object: the type of item it dresses as (effect 973) and the slot of each.
DRESSES_AS = 973
SLOTS = {1: 0, 9: 1, 10: 3, 11: 4, 17: 9, 16: 10, 82: 12, 199: 23, 300: 24, 299: 25}
WALK = {f'Anim{name}_{way}' for name in ('Course', 'Marche', 'Statique') for way in (0, 1, 2, 5, 6)}


def colours(image):
    """How much of each colour the picture's solid part has: ([colour], [share]), a vector of length one without its zeros."""
    import numpy
    while image.width * image.height > 512 * 512:
        image = image.resize((image.width // 2, image.height // 2), 0)
    pixels = numpy.asarray(image.convert('RGBA'))
    solid = pixels[pixels[..., 3] > 200][:, :3].astype(int)
    if not len(solid):
        return None
    shares = numpy.concatenate([numpy.bincount(solid * levels // 256 @ (levels * levels, levels, 1), minlength=levels ** 3)
                                for levels in LEVELS])
    there = numpy.flatnonzero(shares)
    return there, numpy.sqrt(shares[there] / len(solid) / len(LEVELS)).astype('float32')


def part(name):
    """A texture's or a skeleton's part, without what tells one of its pictures from another."""
    return re.sub(r'^ColorGray_\d+_|_\d+$', '', str(name))


def _load(path, unity):
    import UnityPy
    reads(unity)
    return UnityPy.load(str(path))


def _skins(job):
    paths, unity = job
    found = {}
    for path in paths:
        parts, picture = set(), None
        for thing in _load(path, unity).objects:
            if thing.type.name == 'MonoBehaviour':
                parts |= {re.sub(r'_\d+$', '', value['name']) for value in thing.read_typetree().get('m_values', ())}
            elif thing.type.name == 'Texture2D':
                picture = colours(thing.read().image)
        if picture is not None:
            found[int(re.search(r'skin_(\d+)', path.name)[1])] = parts, picture
    return found


def _bones(job):
    """The skeletons of what walks beside a character or carries them: ('pet' or 'mount', the names of its parts, colours)."""
    paths, unity = job
    found = {}
    for path in paths:
        moves, nodes, picture = set(), [], None
        things = _load(path, unity).objects
        for thing in things:
            if thing.type.name == 'MonoBehaviour':
                row = thing.read_typetree()
                if 'animations' in row:
                    moves, nodes = {move['name'] for move in row['animations']}, row['exposedNodeNames']
        if not WALK <= moves:
            continue
        carries = any('carried' in str(node) for node in nodes)
        for thing in things:
            if thing.type.name == 'Texture2D':
                picture = colours(thing.read().image)
        if picture is not None:
            found[int(re.search(r'bone_(\d+)', path.name)[1])] = 'mount' if carries else 'pet', \
                {part(node) for node in nodes} if carries else set(), picture
    return found


def _icons(job):
    path, wanted, unity = job
    found = {}
    for name, pointer in _load(path, unity).container.items():
        number = Path(name).stem
        if pointer.type.name == 'Texture2D' and number in wanted and int(number) not in found:
            found[int(number)] = colours(pointer.deref().read().image)
    return {number: picture for number, picture in found.items() if picture is not None}


def shown(tables, ridden):
    """The numbers of the icons the looks are worked out from; ridden: the types of the items that are mounts."""
    types = {kind for kinds, _ in DRESSED.values() for kind in kinds} | {*PETS, *PETSMOUNTS, *HARNESSES, *ridden}
    icons = {row['iconId'] for row in tables('items').values() if row['typeId'] in types}
    return icons | {icon for row in tables('livingobjectskinsmoods').values() for icon in row['moods'][0]['values']}


def widest(picture, shades):
    """The shades, the one that covers more of the picture first."""
    import numpy
    finest = LEVELS[-1]
    there, shares = picture
    kept = there >= sum(levels ** 3 for levels in LEVELS[:-1])
    bins = there[kept] - sum(levels ** 3 for levels in LEVELS[:-1])
    painted = numpy.stack([bins // finest ** 2, bins // finest % finest, bins % finest], 1) * 256 / finest
    away = numpy.stack([numpy.abs(painted - [shade >> 16 & 255, shade >> 8 & 255, shade & 255]).sum(1) for shade in shades])
    covered = [(shares[kept][away.argmin(0) == at] ** 2).sum() for at in range(len(shades))]
    return [shades[at] for at in sorted(range(len(shades)), key=lambda at: -covered[at])]


def pictures(content, wanted, unity):
    """(skins, bones, icons) of a client; `wanted`: the numbers of the icons to read."""
    def split(folder, pattern, count):
        paths = sorted(path for path in folder.iterdir() if re.fullmatch(pattern, path.name))
        return [(paths[start::count], unity) for start in range(count)]

    wanted = sorted(str(number) for number in wanted)
    with ProcessPoolExecutor(WORKERS) as pool:
        jobs = [pool.map(_skins, split(content / 'Characters/Skins', r'skins_assets_skin_\d+\.bundle', 40)),
                pool.map(_bones, split(content / 'Characters/Bones', r'bones_assets_bone_\d+\.bundle', 80)),
                pool.map(_icons, [(content / 'Picto/Items/item_assets_2x.bundle', set(wanted[start::4]), unity) for start in range(4)])]
        return tuple({key: value for found in job for key, value in found.items()} for job in jobs)


def match(items, looks):
    """{item: look} of the path that agrees best with the colours and with the order."""
    return path(items, looks)[0]


def path(items, looks):
    """({item: look}, how well the path agrees).

    items: [(item, colours)] in the order they were made; looks: {look: colours}."""
    import numpy
    if not items or not looks:
        return {}, 0
    ids = sorted(looks)
    def table(pictures):
        filled = numpy.zeros((len(pictures), sum(levels ** 3 for levels in LEVELS)), 'float32')
        for row, (there, shares) in zip(filled, pictures):
            row[there] = shares
        return filled

    likeness = table([picture for _, picture in items]) @ table([looks[key] for key in ids]).T * COLOURS
    places = numpy.arange(len(ids))
    ahead = places[None, :] - places[:, None]
    step = numpy.maximum(-JUMP, -STEP * numpy.abs(ahead - 1))
    step[ahead == 0] = -1.5
    best, came = likeness[0], []
    for row in likeness[1:]:
        ways = best[:, None] + step
        came.append(ways.argmax(0))
        best = ways.max(0) + row
    at = int(best.argmax())
    agreed, places = float(best[at]), [at]
    for back in reversed(came):
        at = int(back[at])
        places.append(at)
    return {item: ids[place] for (item, _), place in zip(items, reversed(places))}, agreed


def worn(tables, skins, bones, icons):
    """imported/item_looks.json: what each item puts on a character, hangs beside them or seats them on."""
    items, pointed = tables('items'), tables.pointed('items')
    # What the classes themselves are drawn with is nobody's hat.
    own = {int(skin) for name in ('bodies', 'heads') for row in tables(name).values() for skin in re.findall(r'\d+', str(row['skins']))}

    def matched(types, looks, order):
        """One entry per icon: an item and its ceremonial twin may share it."""
        sharing = defaultdict(list)
        for key, row in items.items():
            if row['typeId'] in types and row['iconId'] in icons:
                sharing[row['iconId']].append(key)
        first = {icon: min(order(key) for key in keys) for icon, keys in sharing.items()}
        entries = [(icon, icons[icon]) for icon in sorted(sharing, key=lambda icon: (first[icon], icon))]
        return {key: look for icon, look in match(entries, looks).items() for key in sharing[icon]}

    def by_appearance(key):
        # The number a pet's or a mount's row carries grows with its skeleton's.
        number = items[key]['appearanceId']
        return number == 0, number or key

    dressed, textures, kinds = {}, {}, {}
    for types, parts in DRESSED.values():
        kinds.update(dict.fromkeys(types, types))
        looks = {skin: picture for skin, (named, picture) in skins.items() if skin not in own and named & set(parts)}
        textures.update(dict.fromkeys(types, looks))
        dressed.update(matched(types, looks, lambda key: key))

    variants, slots, variant_slots = {}, {}, {}
    for key, row in items.items():
        if row['typeId'] == CEREMONIAL_WEAPON:
            slots[key] = WEAPON_SLOTS.get(row['iconId'] // 1000, WEAPON_SLOTS[SWORD])
    for row in tables('livingobjectskinsmoods').values():
        key = row['skinId']
        if key not in items:
            continue
        kind = next((effect['value'] for effect in (pointed[entry['rid']] for entry in items[key]['possibleEffects'])
                     if effect['effectId'] == DRESSES_AS), 0)
        if kind not in SLOTS:
            continue
        shown = row['moods'][0]['values']
        variant_slots[key] = {number: SLOTS[kind] for number in range(1, len(shown) + 1)}
        entries = [(number, icons[icon]) for number, icon in enumerate(shown, 1) if icon in icons]
        # Its textures were made when those of the items around it were.
        near = sorted((abs(other - key), look) for other, look in dressed.items() if items[other]['typeId'] in kinds.get(kind, ()))[:NEIGHBOURS]
        around = sorted(look for _, look in near)[len(near) // 2] if near else 0
        there = textures.get(kind, {})
        far, agreed = path(entries, there)
        close, nearly = path(entries, {look: picture for look, picture in there.items() if abs(look - around) <= SAME_TIME})
        if found := close if nearly + ELSEWHERE * len(entries) >= agreed else far:
            variants[key] = found

    def of(kind):
        return {bone: picture for bone, (what, _, picture) in bones.items() if what == kind}

    scales = {}
    for row in tables('mounts').values():
        bone, *_, scale = row['look'].strip('{}').split('|')
        scales[int(bone)] = int(scale)
    # What is worn for its characteristics, apart from what is worn for its looks.
    equipment = {key: dressed.pop(key) for key in list(dressed) if items[key]['typeId'] in EQUIPMENT}
    pets = {key: dict(b=bone) for key, bone in matched(PETS, of('pet'), by_appearance).items()}
    mounts = {key: dict(b=bone) for key, bone in matched(PETSMOUNTS, of('mount'), by_appearance).items()}
    # A harness is a texture for one of the ridden species: the one whose skeleton has its parts.
    harness = {}
    for skin, (named, picture) in skins.items():
        fits = {bone: len({part(name) for name in named} & bones[bone][1]) / len({part(name) for name in named}) for bone in scales if bone in bones}
        if skin not in own and fits and max(fits.values()) > 0.6:
            harness[skin] = max(fits, key=fits.get), picture
    for key, skin in matched(HARNESSES, {skin: picture for skin, (_, picture) in harness.items()}, by_appearance).items():
        bone = harness[skin][0]
        mounts[key] = dict(b=bone, s=scales[bone], p=skin)

    petsmounts = {key: mounts.pop(key) for key in list(mounts) if items[key]['typeId'] == PETSMOUNT}
    return dict(equipment=dict(sorted(equipment.items())), skins=dict(sorted(dressed.items())), variants=variants, slots=slots, slotsVariante=variant_slots,
                pets=dict(sorted(pets.items())), mounts=dict(sorted(mounts.items())), petsmounts=petsmounts)
