"""Who is where and what they do: worked out from the quests, the dialogues and the tables of the client.

The client has every character's look, words and quests, but not where the server puts them nor what they sell. What it
does tell is read here; the rest is written by hand in content/.
"""
import re
from collections import defaultdict

from world_graph import CENTRE, distance

# The bribe's replies, by what each says in French.
BRIBE = dict(ask='pour la dernière fois', offer='dédommager', keep='Garder vos kamas', listen='couter|coute', another='un autre', leave='Partir',
             shrug='épaules')


def said(row, field):
    """A character's lines: {the line's id: its text's id}."""
    return dict(entry['values'][:2] for entry in row[field])


# Three criminals the jailers call by another name.
CALLED = {'ambi guman': 'guman', 'guerrier du k.o': 'guerrier du chaos', 'fou': 'atcham'}


def plain(name):
    """A name as the lines may have it: no article, no full stop, no capitals."""
    name = re.sub(r"^(les? |la |l')", '', name.lower().rstrip('. '))
    return CALLED.get(name, name)


def wanted(tables, french):
    """The wanted posters: each criminal, the quest it is wanted by and the jailers it is handed to.

    A criminal's drop asks for the quest's step (Qs), whose objectives are catching it and bringing it to a map. The
    jailers are told by their lines, read in French: «Livrer X.», and the bribe's «500 kamas ... concernant X.». A
    jailer's answers to it go in the order of those replies: the refusal, the price and then, for each criminal, the
    papers found, the criminal seen lately and not seen; one jailer keeps the last ones apart, after all the others."""
    steps, objectives, people = tables('queststeps'), tables('questobjectives'), tables('npcs')
    delivered, answers, jailers = defaultdict(dict), {}, []
    for key, npc in sorted(people.items()):
        replies = {reply: french.get(text, '') for reply, text in said(npc, 'dialogReplies').items()}
        paid = {}
        for reply, text in sorted(replies.items()):
            if found := re.fullmatch(r'(?:Lui l|L)ivrer (.+)', text):
                delivered[plain(found[1])].setdefault(key, reply)
            elif found := re.search(r'contre des informations concernant (.+)', text):
                paid[plain(found[1])] = reply
        if not paid:
            continue
        lines = {line: french.get(text, '') for line, text in said(npc, 'dialogMessages').items()}
        paid = sorted(paid.items(), key=lambda entry: entry[1])
        start = max(line for line, text in lines.items() if paid[0][0] in text.lower())
        told = [line for line in sorted(lines) if line >= start]
        papers = [line for line in told if lines[line][:12] == lines[start][:12]]
        if papers[1:] and papers[1] - papers[0] == 2:
            count = len(paid)
            rows = zip(told[:2 * count:2], told[1:2 * count:2], told[2 * count:])
        else:
            rows = ((line, line + 1, line + 2) for line in (papers if len(papers) >= len(paid) else range(start, start + 3 * len(paid), 3)))
        for (name, reply), (found, seen, unseen) in zip(paid, rows):
            answers[key, name] = dict(pay=reply, found=found, seen=seen, unseen=unseen)
        first, second = (line if line in lines and lines[line] not in [lines[other] for other in told] else 0 for line in (start - 2, start - 1))
        asked = min(reply for reply, text in replies.items() if re.search(BRIBE['ask'], text))
        words = {name: min((reply for reply, text in replies.items() if reply > asked - 300 and re.search(pattern, text)), default=0)
                 for name, pattern in BRIBE.items()}
        words['leave'] = words['leave'] or words['shrug']
        jailers.append(dict(npc=key, first=first, second=second, **words))
    posters = []
    for key, monster in tables('monsters').items():
        if not monster.get('isBounty'):
            continue
        name = plain(french.get(int(monster['nameId']), ''))
        handed = [dict(npc=npc, deliver=deliver, **next((answer for (who, whom), answer in answers.items()
                                                         if who == npc and (whom.startswith(called) or name == whom)), {}))
                  for called, jailed in delivered.items() if name == called or name.startswith((called + ' ', called + ' l'))
                  for npc, deliver in jailed.items()]
        for drop in monster['drops']:
            step = re.match(r'Qs=(\d+)', drop['criterions'] or '')
            goals = [objectives[number] for number in steps[int(step[1])]['objectiveIds']] if step and int(step[1]) in steps else []
            if len(goals) == 2:
                posters.append(dict(quest=steps[int(step[1])]['questId'], monster=key, subareas=monster['subareas'], catch=goals[0]['id'],
                                    deliver=goals[1]['id'], map=goals[1]['mapId'], follower=drop['objectId'], jailers=handed))
                break
    return dict(jailers=jailers, wanted=posters)


# ── Where everybody stands ─────────────────────────────────────────────────────────────────────────────────────────────

TALKED_TO = {1, 2, 3, 9, 12}  # the kinds of objective whose first parameter is somebody to go and see
ONLY_QUESTS = re.compile(r'[()&|]|Q[afc][=!]\d+')
APART = 3


def placements(world, written=()):
    """Where the quests say somebody stands: who gives one, on its starting map, and whom an objective sends you to, on its map.

    Somebody with several maps lives where a quest starts, or where most objectives find them; on the others they stand only
    while the objective that takes them there is under way. The client has no cell for anybody: each takes the free one
    nearest the middle, away from the others of the map, from what is used there and from its ways out. 'written' is what
    content/npcs/spawns.json says: whom it settles somewhere is left to it, and where it puts somebody nobody else stands."""
    npcs, quests, steps_of = world.tables('npcs'), world.tables('quests'), {}
    for quest in quests.values():
        steps_of.update((step, quest['id']) for step in quest['stepIds'])
    gives, met = defaultdict(lambda: defaultdict(list)), defaultdict(lambda: defaultdict(list))
    for key, quest in sorted(quests.items()):
        for start in quest['startPosition']:
            if start['npcId'] in npcs and start['mapId'] in world.maps and start['mapId'] > 0:
                gives[start['npcId']][start['mapId']].append(key)
    for key, objective in sorted(world.tables('questobjectives').items()):
        who = objective['parameters']['parameter0']
        if objective['typeId'] in TALKED_TO and who in npcs and objective['mapId'] in world.maps and objective['mapId'] > 0 and objective['stepId'] in steps_of:
            met[who][objective['mapId']].append(key)

    def given(numbers):
        """When somebody who only gives quests is there: one can be started, is under way or is done."""
        told = []
        for number in numbers:
            begins = quests[number]['startCriterion'] or ''
            if not begins or ONLY_QUESTS.sub('', begins):
                return ''
            told.append(f'({begins})|Qa={number}|Qf={number}')
        return '|'.join(told)

    settled, standing = defaultdict(dict), defaultdict(list)
    for row in written:
        there = not row.get('remove')
        settled[row['npc']][row['map']] = settled[row['npc']].get(row['map'], False) or there and not row.get('criterion')
        if there and row.get('cell', -1) >= 0:
            standing[row['map']].append(row['cell'])
    here = defaultdict(list)
    for who in sorted(gives.keys() | met.keys()):
        own = settled[who]
        maps = (gives[who].keys() | met[who].keys()) - own.keys()
        if any(own.values()) or not maps:
            continue
        home = max(sorted(maps), key=lambda key: (key in gives[who], len(gives[who][key]) + len(met[who][key])))
        for key in sorted(maps):
            if key == home:
                here[key].append((who, '' if met[who][key] else given(gives[who][key])))
            elif met[who][key]:
                here[key].append((who, '|'.join(f'Qo={objective}' for objective in met[who][key])))
    result = []
    for key, people in sorted(here.items()):
        row = world.maps[key]
        taken = {element['c'] for element in row['elements']} | set(row['edge'])
        free = sorted(row['walk'], key=lambda cell: (distance(cell, CENTRE), cell))
        stood = list(standing[key])
        for who, criterion in people:
            cell = next((cell for cell in free if all(distance(cell, other) >= APART for other in stood) and all(distance(cell, other) > 1 for other in taken)),
                        next((cell for cell in free if cell not in stood and cell not in taken), None))
            if cell is None:
                continue
            stood.append(cell)
            result.append(dict(map=key, npc=who, cell=cell, orientation=1 if cell % 14 < 7 else 3, **(dict(criterion=criterion) if criterion else {})))
    return dict(spawns=result)
