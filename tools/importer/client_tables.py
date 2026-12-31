"""The catalogues that are one of the client's tables, or a few of them, under the names the server reads.

Each function gets the tables and the client's texts. What none of them says comes from known.py.
"""
import re

import known


def short(number):
    """Unity keeps 32 bits: 1.2 comes out as 1.2000000476837158."""
    return float(f'{number:.7g}') if isinstance(number, float) else number


def flag(value):
    return bool(value)


def said(text, row, field='nameId'):
    return text.get(int(row[field]), '')


def records(table, make):
    """The client's rows in the order of their id."""
    return [dict(id=key, **make(row)) for key, row in sorted(table.items())]


def copied(**names):
    """A row's fields under the server's names: server='client'."""
    return lambda row: {ours: row[theirs] for ours, theirs in names.items()}


def growth(tables, kind):
    """What the characteristics of each item that grows gain by level: pets (1) and rides (2)."""
    kinds = {key: row['evolutiveTypeId'] for key, row in tables('itemtypes').items()}
    effects = tables('evolutiveeffects')
    return {key: [dict(action=effect['actionId'], ranges=[[int(band['values'][0]), *(short(value) for value in band['values'][1:])] for band in effect['progressionPerLevelRange']])
                  for effect in (effects[number] for number in row['evolutiveEffectIds'])]
            for key, row in sorted(tables('items').items()) if kinds.get(row['typeId']) == kind and row['evolutiveEffectIds']}


def activity_suggestions(tables, text):
    fields = copied(category='categoryId', level='level', map='mapId')
    return dict(categories=records(tables('activitysuggestioncategories'), copied(parent='parentId')),
                suggestions=records(tables('activitysuggestions'), lambda row: dict(
                    fields(row), large=flag(row['isLarge']), start=int(row['startDate']), end=int(row['endDate']))))


CERTIFICATES = 24  # the item type of what gives a role in the wars of alliances


def alliances(tables, text):
    english = text.within('en')
    prism = {emblem: further for first, last, further in known.PRISM_SKINS for emblem in range(first, last + 1)}
    certificates = {said(english, row): key for key, row in tables('items').items() if row['typeId'] == CERTIFICATES}

    def certificate(row):
        role = said(english, row)
        return next((key for name, key in certificates.items() if 'Certificate' in name and role in name), 0)

    named = lambda **names: lambda row: dict(copied(**names)(row), name=said(text, row))
    return dict(ranks=records(tables('allianceranks'), lambda row: dict(name=said(text, row), order=row['order'], modifiable=flag(row['isModifiable']), icon=row['gfxId'])),
        rights=records(tables('alliancerights'), named(groupId='groupId', order='order')),
        rightGroups=records(tables('alliancerightgroups'), named(order='order')),
        tagTypes=records(tables('alliancetagtypes'), named()),
        tags=records(tables('alliancetags'), named(typeId='typeId', order='order')),
        kothRoles=records(tables('kothroles'), lambda row: dict(default=flag(row['isDefault']), name=said(text, row), certificate=certificate(row))),
        taxCollectorFirstNames=records(tables('taxcollectorfirstnames'), lambda row: dict(name=said(text, row, 'firstnameId'))),
        taxCollectorNames=records(tables('taxcollectornames'), named()),
        emblemSymbols=[dict(id=key, skinId=row['skinId'], colorizable=flag(row['colorizable']), prismSkinId=row['skinId'] + prism[key] if key in prism else 0)
                       for key, row in sorted(tables('emblemsymbols').items())])


def almanax(tables, text):
    steps = {objective: step for step, row in tables('queststeps').items() for objective in row['objectiveIds']}
    quests = {step: quest for quest, row in tables('quests').items() for step in row['stepIds']}
    criteria = tables('bonusescriterions')

    def bonus(key):
        row = tables('bonuses')[key]
        named = [criteria[each] for each in row['criterionsIds']]
        return dict(amount=row['amount'], criteria=[[each['type'], each['value']] for each in named], id=key, type=row['type'])

    def day(row):
        return dict(bonuses=[bonus(key) for key in row['bonusesIds']], category=row['categoryId'], dates=row['dates'],
                    description=int(row['descId']), name=int(row['nameId']), objective=row['objectiveId'],
                    quest=quests[steps[row['objectiveId']]], saint=row['npcId'])
    return dict(days={str(key): day(row) for key, row in sorted(tables('almanaxcalendars').items())})


def areas(tables, text):
    return dict(areas={str(key): int(row['nameId']) for key, row in sorted(tables('areas').items())})


def bombs(tables, text):
    fields = copied(instant='instantSpellId', chain='chainReactionSpellId', combo='comboCoeff', explosion='explodSpellId', wall='wallId')
    return {str(key): fields(row) for key, row in sorted(tables('spellbombs').items())}


def wild_rides(tables, english):
    """The monsters that are rides still to be caught: {monster: ride}. Both have the same name, but for a "Wild" before it."""
    rides = {said(english, row): key for key, row in tables('rides').items()}
    names = {key: said(english, row) for key, row in tables('monsters').items()}
    return {key: rides[name.removeprefix(known.WILD)] for key, name in sorted(names.items())
            if name.startswith(known.WILD) and name.removeprefix(known.WILD) in rides}


def ride_experience(tables):
    """The curve of a ride's level, which the client keeps as a script."""
    curve = re.search(r'([\d.]+) \* lvl\^([\d.]+)', tables('luaformulas')[known.RIDE_FORMULA]['formula'])
    return dict(coefficient=float(curve[1]), exponent=float(curve[2]), maxLevel=tables('evolutiveitemtypes')[2]['maxLevel'])


def breeding(tables, text):
    skills, rides = tables('skills'), tables('rides')
    wild = wild_rides(tables, text.within('en'))
    species = {**{monster: rides[ride]['speciesId'] for monster, ride in wild.items()}, **known.ALSO_WILD}

    def gauge(row):
        # The client writes them in any order; the server walks them upwards.
        tiers = sorted(row['tierMaxValues'], key=lambda tier: tier['tier'])
        return dict(name=row['name'], tiers=[dict(max=tier['tier'], consumptionTick=tier['consumptionTick']) for tier in tiers])

    def paddock(key, row):
        place, element, cell = known.GATES[key]
        return dict(id=key, name=said(text, row), skill=row['skillId'], minLevel=skills[row['skillId']]['levelMin'], mapId=place, element=element, cell=cell)

    ride = copied(species='speciesId', generation='generation', geneticWeight='geneticWeight', item='linkedItemGid', extraction='extractionRewardQuantity',
                  senileExtraction='senileExtractionRewardQuantity', tokens='breedingTokenRewardQuantity', breedingXp='breedingExperienceRewardQuantity')
    return dict(gateType=known.GATE_TYPE, paddocks=[paddock(key, row) for key, row in sorted(tables('paddocks').items()) if key in known.GATES],
        paddockGauges=records(tables('paddockgauges'), gauge),
        rides=records(rides, lambda row: dict(
            name=said(text, row), **ride(row), parents=[[pair['parent1'], pair['parent2']] for pair in row['parents']],
            children=[[pair['parent'], pair['child']] for pair in row['children']])),
        species=records(tables('ridespecies'), lambda row: dict(name=said(text, row), extractionItem=row['extractionRewardGid'])),
        rideGauges=records(tables('ridegauges'), copied(max='maxValue', minMood='minMood', maxMood='maxMood')),
        foods=[dict(item=row['gid'], type=row['typeId'], family=row['familyId']) for _, row in sorted(tables('ridefoods').items())],
        evolutive=growth(tables, 2), rideExperience=ride_experience(tables), wildRides=wild,
        captureNets=[dict(item=item, spell=spell, wild=sorted(key for key, kind in species.items() if taken in (None, kind)), radius=radius, multiplier=times)
                     for item, spell, taken, radius, times in known.NETS])


def character_experience(tables, text):
    return {str(key): int(row['experiencePoints']) for key, row in sorted(tables('characterxpmappings').items())}


def companions(tables, text):
    characteristics, spells = tables('companioncharacteristics'), tables('companionspells')

    def spell(row):
        return dict(spell=row['spellId'], grades=[[int(number) for number in pair.split(',')] for pair in row['gradeByLevel'].split(';') if pair])

    return [dict(id=key, nameId=int(row['nameId']), look=row['look'], startingSpellLevelId=row['startingSpellLevelId'],
                 characteristics=[dict(carac=characteristics[each]['caracId'], ranges=[[short(number) for number in pair['values']] for pair in characteristics[each]['statPerLevelRange']])
                                  for each in row['characteristics']],
                 spells=[spell(spells[each]) for each in row['spells']])
            for key, row in sorted(tables('companions').items())]


COSMETICS = {113, 199, 246, 247, 248, 249, 250, 251, 252, 299, 300, 324}  # the types of the items that are only worn to be seen


def cosmetics(tables, text):
    return dict(types={str(key): said(text, tables('itemtypes')[key]) for key in sorted(COSMETICS)},
                items={str(key): dict(t=row['typeId'], a=row['appearanceId'], l=row['level']) for key, row in sorted(tables('items').items()) if row['typeId'] in COSMETICS},
                appearances={str(key): dict(t=row['type'], d=row['data'], p=row['usePlayerLook']) for key, row in sorted(tables('appearances').items())})


def guild_halls(tables, text):
    """The halls and their rooms, the maps of the hall's own subarea."""
    english, inside = text.within('en'), {}
    for key, row in sorted(tables('mapsinformation').items()):
        inside.setdefault(row['subAreaId'], []).append(dict(mapId=key, name=said(english, row)))

    def hall(key, row):
        rooms = inside.get(row['subareaId'], [])
        entrance = next((room['mapId'] for room in rooms if room['name'] == known.HALL_ENTRANCE), 0)
        return dict(id=key, name=said(text, row), subareaId=row['subareaId'], streetMapId=row['mapId'], functionRoom=entrance,
                    entrance=dict(mapId=entrance, cellId=known.HALL_CELLS.get(key, -1)), rooms=rooms)
    return dict(themes=records(tables('guildhallthemes'), lambda row: dict(name=said(text, row), order=row['order'])),
                halls=[hall(key, row) for key, row in sorted(tables('guildhalls').items())])


def guild_level_rewards(tables, text):
    return dict(rewards=[dict(level=row['level'], picto=row['picto'], nameId=int(row['nameId']), descriptionId=int(row['descriptionId']))
                                  for _, row in sorted(tables('guildlevelrewards').items())])


def guild_missions(tables, text):
    milestones = tables('guildmissionmilestones')

    def milestone(key):
        row = milestones[key]
        return dict(id=key, level=row['milestoneLevel'], activityPoints=row['activityPoint'], experience=row['xp'], acknowledgmentPoints=row['acknowledgmentPoint'])

    same = lambda *names: copied(**{name: name for name in names})
    mission = same('categoryId', 'superCategoryId', 'rankId', 'gradeId', 'recommendedLevel', 'objectives')
    objective = same('missionId', 'superCategoryId', 'order', 'activationCriterion', 'alterationId', 'areaId', 'subareaId', 'mapId', 'monsterId', 'quantity',
                     'familyId', 'familyMonsters', 'minLevel', 'intensity', 'stage', 'seedId', 'objectId', 'quests')
    paid = copied(activityPoints='activityPoint', tokens='token')
    return dict(activities=records(tables('guildmissionactivities'), lambda row: dict(
            name=said(text, row), **same('level', 'recommendedPlayers', 'rerollCost')(row), milestones=[milestone(key) for key in row['milestonesIds']])),
        ranks=records(tables('guildmissionranks'), lambda row: dict(name=said(text, row))),
        grades=records(tables('guildmissiongrades'), lambda row: dict(rankId=row['rankId'], **paid(row))),
        superCategories=records(tables('guildmissionsupercategories'), lambda row: dict(name=said(text, row))),
        missions=records(tables('guildmissions'), lambda row: dict(name=said(text, row), **mission(row), **paid(row))),
        objectives=records(tables('guildmissionobjectives'), lambda row: dict(
            description=said(text, row, 'descriptionId'), inDungeon=flag(row['inDungeon']), **objective(row))))


LANGUAGES = 'de', 'en', 'es', 'fr', 'pt'


def haven_bag(tables, text):
    languages = {language: text.within(language) for language in LANGUAGES}
    return dict(names={str(key): {language: said(names, row) for language, names in languages.items()} for key, row in sorted(tables('havenbagthemes').items())},
                themes={str(key): row['mapId'] for key, row in sorted(tables('havenbagthemes').items())},
                furniture={str(key): dict(t=row['themeId'], g=row['gfxId'], b=row['blocksMovement']) for key, row in sorted(tables('havenbagfurnitures').items())})


def idles(tables, text):
    return dict(idles={str(key): dict(breed=row['breed'], known=row['known'], animation=row['animationKey']) for key, row in sorted(tables('idles').items())})


DIVISIONS = {'I': 1, 'II': 2, 'III': 3, 'IV': 4, 'V': 5}


def koliseum_leagues(tables, text):
    english = text.within('en')

    def league(row):
        tier, _, division = said(english, row).partition(' ')
        return dict(nameId=int(row['nameId']), tier=tier, division=DIVISIONS.get(division, 1), ornamentId=row['ornamentId'],
                    low=row['lowRatingBound'], high=row['highRatingBound'], last=flag(row['isLastLeague']))
    return dict(leagues=records(tables('arenaleagues'), league))


def legendary_hunts(tables, text):
    fields = copied(level='level', monster='monsterId', chest='chestId', mapItem='mapItemId', xpRatio='xpRatio')
    return dict(hunts={str(key): dict(nameId=int(row['nameId']), **fields(row)) for key, row in sorted(tables('legendarytreasurehunts').items())})


def messages(tables, text):
    kinds = {}
    for _, row in sorted(tables('infomessages').items()):
        if (sentence := text.get(int(row['textId']))) is not None:
            kinds.setdefault(str(row['typeId']), {})[str(row['messageId'])] = sentence
    return dict(messages=kinds)


def veteran_rewards(tables, text):
    return dict(rewards=records(tables('veteranrewards'), copied(days='requiredSubDays', item='itemGID', quantity='itemQuantity')))


def dreams(tables, text):
    intensity = copied(**{name: name for name in ('intensity', 'dropBonus', 'xpBonus', 'money', 'additionalLife', 'droplegend', 'dreamFragments')})
    return dict(intensities=records(tables('infinitedreamintensities'), lambda row: dict(
                    nameId=int(row['nameId']), **{name: short(value) for name, value in intensity(row).items()})),
                rewards={str(key): dict(nameId=int(row['nameId']), actions=row['actions']) for key, row in sorted(tables('infinitedreamrewards').items())},
                actions={str(key): row['effect']['actionId'] for key, row in sorted(tables('infinitedreamrewardactions').items())})


CATALOGUES = {
    'activity_suggestions.json': activity_suggestions,
    'alliances.json': alliances,
    'almanax.json': almanax,
    'areas.json': areas,
    'bombs.json': bombs,
    'breeding.json': breeding,
    'character_xp.json': character_experience,
    'companions.json': companions,
    'cosmetics.json': cosmetics,
    'guild_halls.json': guild_halls,
    'guild_level_rewards.json': guild_level_rewards,
    'guild_missions.json': guild_missions,
    'havenbag.json': haven_bag,
    'idles.json': idles,
    'kolossium_leagues.json': koliseum_leagues,
    'legendary_hunts.json': legendary_hunts,
    'messages.json': messages,
    'dreams.json': dreams,
    'veteran_rewards.json': veteran_rewards,
}
