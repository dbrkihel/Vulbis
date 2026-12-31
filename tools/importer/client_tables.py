"""The catalogues that are one of the client's tables, or a few of them, under the names the server reads.

Each function gets the tables, the client's texts and the catalogue there was. What it reads is the client's; a field
that is in no table (the cell of a paddock's gate, the monsters of a raid's goal) stays as it was in the earlier one.
"""


def short(number):
    """Unity keeps 32 bits: 1.2 comes out as 1.2000000476837158."""
    return float(f'{number:.7g}') if isinstance(number, float) else number


def flag(value):
    return bool(value)


def said(text, row, field='nameId'):
    return text.get(int(row[field]), '')


def by_id(earlier, name):
    return {row['id']: row for row in earlier.get(name, ())}


def records(table, earlier, make):
    """The client's rows in the order of their id, over what the earlier ones had that no table says."""
    return [dict(earlier.get(key, {}), id=key, **make(row)) for key, row in sorted(table.items())]


def copied(**names):
    """A row's fields under the server's names: server='client'."""
    return lambda row: {ours: row[theirs] for ours, theirs in names.items()}


def activity_suggestions(tables, text, earlier):
    fields = copied(category='categoryId', level='level', map='mapId')
    return dict(earlier,
                categories=records(tables('activitysuggestioncategories'), {}, copied(parent='parentId')),
                suggestions=records(tables('activitysuggestions'), {}, lambda row: dict(
                    fields(row), large=flag(row['isLarge']), start=int(row['startDate']), end=int(row['endDate']))))


def alliances(tables, text, earlier):
    named = lambda **names: lambda row: dict(copied(**names)(row), name=said(text, row))
    return dict(
        earlier,
        ranks=records(tables('allianceranks'), {}, lambda row: dict(name=said(text, row), order=row['order'], modifiable=flag(row['isModifiable']), icon=row['gfxId'])),
        rights=records(tables('alliancerights'), {}, named(groupId='groupId', order='order')),
        rightGroups=records(tables('alliancerightgroups'), {}, named(order='order')),
        tagTypes=records(tables('alliancetagtypes'), {}, named()),
        tags=records(tables('alliancetags'), {}, named(typeId='typeId', order='order')),
        kothRoles=records(tables('kothroles'), by_id(earlier, 'kothRoles'), lambda row: {'default': flag(row['isDefault']), 'name': said(text, row)}),
        taxCollectorFirstNames=records(tables('taxcollectorfirstnames'), {}, lambda row: dict(name=said(text, row, 'firstnameId'))),
        taxCollectorNames=records(tables('taxcollectornames'), {}, named()),
        emblemSymbols=records(tables('emblemsymbols'), by_id(earlier, 'emblemSymbols'), lambda row: dict(skinId=row['skinId'], colorizable=flag(row['colorizable']))))


def almanax(tables, text, earlier):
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
    return dict(earlier, days={str(key): day(row) for key, row in sorted(tables('almanaxcalendars').items())})


def areas(tables, text, earlier):
    return dict(earlier, areas={str(key): int(row['nameId']) for key, row in sorted(tables('areas').items())})


def bombs(tables, text, earlier):
    fields = copied(alObjetivo='instantSpellId', cadena='chainReactionSpellId', coeficienteDeCombo='comboCoeff', explosion='explodSpellId', muro='wallId')
    return {str(key): fields(row) for key, row in sorted(tables('spellbombs').items())}


def breeding(tables, text, earlier):
    def gauge(row):
        # The client writes them in any order; the server walks them upwards.
        tiers = sorted(row['tierMaxValues'], key=lambda tier: tier['tier'])
        return dict(name=row['name'], tiers=[dict(max=tier['tier'], consumptionTick=tier['consumptionTick']) for tier in tiers])

    ride = copied(species='speciesId', generation='generation', geneticWeight='geneticWeight', item='linkedItemGid', extraction='extractionRewardQuantity',
                  senileExtraction='senileExtractionRewardQuantity', tokens='breedingTokenRewardQuantity', breedingXp='breedingExperienceRewardQuantity')
    return dict(
        earlier,
        paddocks=records(tables('paddocks'), by_id(earlier, 'paddocks'), lambda row: dict(name=said(text, row), skill=row['skillId'])),
        paddockGauges=records(tables('paddockgauges'), {}, gauge),
        rides=records(tables('rides'), {}, lambda row: dict(
            name=said(text, row), **ride(row), parents=[[pair['parent1'], pair['parent2']] for pair in row['parents']],
            children=[[pair['parent'], pair['child']] for pair in row['children']])),
        species=records(tables('ridespecies'), {}, lambda row: dict(name=said(text, row), extractionItem=row['extractionRewardGid'])),
        rideGauges=records(tables('ridegauges'), {}, copied(max='maxValue', minMood='minMood', maxMood='maxMood')),
        foods=[dict(item=row['gid'], type=row['typeId'], family=row['familyId']) for _, row in sorted(tables('ridefoods').items())])


def character_experience(tables, text, earlier):
    return {str(key): int(row['experiencePoints']) for key, row in sorted(tables('characterxpmappings').items())}


def companions(tables, text, earlier):
    characteristics, spells = tables('companioncharacteristics'), tables('companionspells')

    def spell(row):
        return dict(spell=row['spellId'], grades=[[int(number) for number in pair.split(',')] for pair in row['gradeByLevel'].split(';') if pair])

    return [dict(id=key, nameId=int(row['nameId']), look=row['look'], startingSpellLevelId=row['startingSpellLevelId'],
                 characteristics=[dict(carac=characteristics[each]['caracId'], ranges=[[short(number) for number in pair['values']] for pair in characteristics[each]['statPerLevelRange']])
                                  for each in row['characteristics']],
                 spells=[spell(spells[each]) for each in row['spells']])
            for key, row in sorted(tables('companions').items())]


def cosmetics(tables, text, earlier):
    types = {int(key) for key in earlier['types']}
    return dict(earlier,
                items={str(key): dict(t=row['typeId'], a=row['appearanceId'], l=row['level']) for key, row in sorted(tables('items').items()) if row['typeId'] in types},
                appearances={str(key): dict(t=row['type'], d=row['data'], p=row['usePlayerLook']) for key, row in sorted(tables('appearances').items())})


def guild_halls(tables, text, earlier):
    return dict(earlier, themes=records(tables('guildhallthemes'), {}, lambda row: dict(name=said(text, row), order=row['order'])),
                halls=records(tables('guildhalls'), by_id(earlier, 'halls'), lambda row: dict(name=said(text, row), subareaId=row['subareaId'], streetMapId=row['mapId'])))


def guild_level_rewards(tables, text, earlier):
    return dict(earlier, rewards=[dict(level=row['level'], picto=row['picto'], nameId=int(row['nameId']), descriptionId=int(row['descriptionId']))
                                  for _, row in sorted(tables('guildlevelrewards').items())])


def guild_missions(tables, text, earlier):
    milestones = tables('guildmissionmilestones')

    def milestone(key):
        row = milestones[key]
        return dict(id=key, level=row['milestoneLevel'], activityPoints=row['activityPoint'], experience=row['xp'], acknowledgmentPoints=row['acknowledgmentPoint'])

    same = lambda *names: copied(**{name: name for name in names})
    mission = same('categoryId', 'superCategoryId', 'rankId', 'gradeId', 'recommendedLevel', 'objectives')
    objective = same('missionId', 'superCategoryId', 'order', 'activationCriterion', 'alterationId', 'areaId', 'subareaId', 'mapId', 'monsterId', 'quantity',
                     'familyId', 'familyMonsters', 'minLevel', 'intensity', 'stage', 'seedId', 'objectId', 'quests')
    paid = copied(activityPoints='activityPoint', tokens='token')
    return dict(
        earlier,
        activities=records(tables('guildmissionactivities'), {}, lambda row: dict(
            name=said(text, row), **same('level', 'recommendedPlayers', 'rerollCost')(row), milestones=[milestone(key) for key in row['milestonesIds']])),
        ranks=records(tables('guildmissionranks'), {}, lambda row: dict(name=said(text, row))),
        grades=records(tables('guildmissiongrades'), {}, lambda row: dict(rankId=row['rankId'], **paid(row))),
        superCategories=records(tables('guildmissionsupercategories'), {}, lambda row: dict(name=said(text, row))),
        missions=records(tables('guildmissions'), {}, lambda row: dict(name=said(text, row), **mission(row), **paid(row))),
        objectives=records(tables('guildmissionobjectives'), {}, lambda row: dict(
            description=said(text, row, 'descriptionId'), inDungeon=flag(row['inDungeon']), **objective(row))))


def haven_bag(tables, text, earlier):
    # A theme the client dropped stays: a bag may be wearing it.
    return dict(earlier, themes={**earlier['themes'], **{str(key): row['mapId'] for key, row in sorted(tables('havenbagthemes').items())}},
                furniture={str(key): dict(t=row['themeId'], g=row['gfxId'], b=row['blocksMovement']) for key, row in sorted(tables('havenbagfurnitures').items())})


def idles(tables, text, earlier):
    return dict(earlier, idles={str(key): dict(breed=row['breed'], known=row['known'], animation=row['animationKey']) for key, row in sorted(tables('idles').items())})


def koliseum_leagues(tables, text, earlier):
    return dict(earlier, ligas=records(tables('arenaleagues'), by_id(earlier, 'ligas'), lambda row: dict(
        nameId=int(row['nameId']), ornamentId=row['ornamentId'], low=row['lowRatingBound'], high=row['highRatingBound'], last=flag(row['isLastLeague']))))


def legendary_hunts(tables, text, earlier):
    fields = copied(level='level', monster='monsterId', chest='chestId', mapItem='mapItemId', xpRatio='xpRatio')
    return dict(earlier, hunts={str(key): dict(nameId=int(row['nameId']), **fields(row)) for key, row in sorted(tables('legendarytreasurehunts').items())})


def messages(tables, text, earlier):
    kinds = {}
    for _, row in sorted(tables('infomessages').items()):
        if (sentence := text.get(int(row['textId']))) is not None:
            kinds.setdefault(str(row['typeId']), {})[str(row['messageId'])] = sentence
    return dict(earlier, mensajes=kinds)


def veteran_rewards(tables, text, earlier):
    return dict(earlier, rewards=records(tables('veteranrewards'), {}, copied(days='requiredSubDays', item='itemGID', quantity='itemQuantity')))


def dreams(tables, text, earlier):
    intensity = copied(**{name: name for name in ('intensity', 'dropBonus', 'xpBonus', 'money', 'additionalLife', 'droplegend', 'dreamFragments')})
    return dict(earlier,
                intensities=records(tables('infinitedreamintensities'), {}, lambda row: dict(
                    nameId=int(row['nameId']), **{name: short(value) for name, value in intensity(row).items()})),
                rewards={str(key): dict(nameId=int(row['nameId']), actions=row['actions']) for key, row in sorted(tables('infinitedreamrewards').items())},
                actions={str(key): row['effect']['actionId'] for key, row in sorted(tables('infinitedreamrewardactions').items())})


CATALOGUES = {
    'activity_suggestions_3.6.10.11.json': activity_suggestions,
    'alliances_3.6.10.11.json': alliances,
    'almanax_3.6.10.10.json': almanax,
    'areas_3.6.10.10.json': areas,
    'bombas.json': bombs,
    'breeding_3.6.10.11.json': breeding,
    'character_xp.json': character_experience,
    'companions_3.6.10.11.json': companions,
    'cosmetics.json': cosmetics,
    'guild_halls_3.6.10.11.json': guild_halls,
    'guild_level_rewards_3.6.10.11.json': guild_level_rewards,
    'guild_missions_3.6.10.11.json': guild_missions,
    'havenbag.json': haven_bag,
    'idles.json': idles,
    'koliseo_ligas_3.6.10.10.json': koliseum_leagues,
    'legendary_hunts_3.6.10.11.json': legendary_hunts,
    'mensajes_3.6.10.10.json': messages,
    'suenos_3.6.10.10.json': dreams,
    'veteran_rewards_3.6.10.11.json': veteran_rewards,
}
