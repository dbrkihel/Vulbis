"""Synthetic Unity type trees; these tests do not require a client install."""
import json
import sqlite3
import tempfile
import unittest
from pathlib import Path

import catalogue
import world_graph
import element_copies
import importer
import known
from client_assets import INTERACTIVE_ID, map_elements, map_geometry, map_positions, table_rows


class Tables(catalogue.Tables):
    """Tables written in the test instead of read from a client."""

    def __init__(self, **tables):
        self.read = {name: (catalogue.renamed(rows, catalogue.RENAMED.get(name, {})), refs)
                     for name, (rows, refs) in tables.items()}


class ImporterTests(unittest.TestCase):
    def test_table_joins_by_reference_id_not_position(self):
        root = {'objectsById': {'m_keys': [21, 2], 'm_values': [{'rid': 8}, {'rid': 6}]},
                'references': {'RefIds': [{'rid': 6, 'data': 'second'}, {'rid': 8, 'data': 'first'}]}}
        self.assertEqual(table_rows(root), {'21': 'first', '2': 'second'})
        root['references']['RefIds'].append({'rid': 9, 'data': 'an effect of the first'})
        self.assertEqual(table_rows(root, pointed=True)[1], {9: 'an effect of the first'})

    def test_cell_eligibility_and_border_destination_order(self):
        def cell(number, **fields):
            return dict(cellNumber=number, **({'mov': 1, 'los': 1, 'farmCell': 0,
                        'havenbagCell': 0, 'red': 0, 'blue': 0} | fields))

        row = dict(id=12, topNeighbourId=1, leftNeighbourId=2, bottomNeighbourId=3, rightNeighbourId=4,
                   cellsData=[cell(88, red=1), cell(89, farmCell=1), cell(90, havenbagCell=1),
                              cell(0), cell(91, mov=0, los=0, blue=1)])
        self.assertEqual(map_geometry(row), dict(walk=[88, 90], edge=[0], fight=[88, 0], opaque=[91],
                                                red=[88], blue=[91], neighbors=[4, 3, 2, 1]))
        row['cellsData'].append(cell(88))
        with self.assertRaisesRegex(ValueError, 'duplicate cell'):
            map_geometry(row)

    def test_rows_keep_the_dump_s_arrays_and_numbers(self):
        self.assertEqual(catalogue.unity(dict(m_flags=1, colorable=True, scripts=[dict(id=17, levels=[])])),
                         dict(m_flags=1, colorable=1, scripts={'Array': [dict(id=17, levels={'Array': []})]}))

    def test_renamed_fields_come_under_the_name_the_server_reads(self):
        grade = dict(xp=2112, reductionFire=6, paLostDodge=7, bonusCharacteristics=dict(airDamageBonus=3), initiativeBonus=4)
        tables = Tables(monsters=({31: dict(nameId=5, look='{1}', grades=[grade])}, {}))
        self.assertEqual(tables('monsters')[31]['grades'], [dict(
            gradeXp=2112, fireResistance=6, paDodge=7, bonusCharacteristics=dict(bonusAirDamage=3), initiativeBonus=4)])

    @staticmethod
    def world():
        db = sqlite3.connect(':memory:')
        db.executescript(Path(importer.__file__).with_name('world.sql').read_text(encoding='utf-8'))
        return db

    def test_an_item_brings_its_effects(self):
        db = self.world()
        tables = Tables(items=({44: dict(nameId='9', typeId=6, possibleEffects=[dict(rid=7)])},
                               {7: dict(effectId=138, diceNum=10, diceSide=20, value=0), 8: dict(itemId=3)}))
        self.assertEqual(catalogue.items(db, tables), 1)
        self.assertEqual(db.execute('SELECT * FROM ItemEffects').fetchall(), [(7, 138, 10, 20, 0)])
        self.assertEqual(db.execute('SELECT Id, NameId FROM ItemTemplates').fetchall(), [(44, 9)])

    @staticmethod
    def spell_tables(**level):
        """One spell with one level: the level's fields beside its own, as a client writes them."""
        row = dict(spellId=7, grade=1, minPlayerLevel=1, apCost=3, minRange=1, range=5, m_flags=0,
                   maxCastPerTurn=0, maxCastPerTarget=0, effects=[], criticalHitProbability=0, initialCooldown=0,
                   globalCooldown=0, minCastInterval=0, maxStack=-1, spellBreed=0, statesCriterion='',
                   criticalEffect=[], **level)
        return Tables(spells=({7: dict(nameId='1', descriptionId='2', iconId=3, typeId=4)}, {}),
                      spelllevels=({70: row}, {}), spellvariants=({1: dict(breedId=9, spellIds=[7])}, {}))

    def test_a_level_that_goes_through_the_prisons_says_so(self):
        for goes in (True, False):
            db = self.world()
            catalogue.spells(db, self.spell_tables(ignorePrisonGlyph=goes))
            self.assertEqual(db.execute('SELECT Id, APCost, IgnorePrisonGlyph FROM SpellLevels').fetchall(), [(70, 3, int(goes))])

    def test_a_set_pays_by_the_pieces_worn(self):
        tables = Tables(itemsets=({9: dict(items=[1, 2], effects=[dict(values=[]), dict(values=[dict(rid=4), dict(rid=5)])])},
                                  {4: dict(effectId=118, diceNum=25, value=0), 5: dict(effectId=125, diceNum=0, value=0)}))
        self.assertEqual(catalogue.item_sets(tables, {}), {'9': dict(items=[1, 2], bonuses={'2': [[118, 25]]})})

    def test_interactive_elements_in_either_map_format(self):
        old = dict(mapData=dict(interactiveElements=[dict(rid=1)], boundingBoxes=[dict(rid=2)], animatedElements=[dict(rid=3)]),
                   references=dict(RefIds=[dict(rid=1, data=dict(m_interactionId=5, cellId=0, gfxId=9)),
                                           dict(rid=2, data=dict(m_interactionId=7, cellId=259, gfxId=301199)),
                                           dict(rid=3, data=dict(m_interactionId=5, cellId=44, gfxId=9))]))
        # Listed twice, the element keeps the entry that has a cell.
        self.assertEqual(map_elements(old), [dict(e=5, c=44, g=9), dict(e=7, c=259, g=301199)])
        new = dict(middlegroundMapElements=[dict(cellId=272, mapElements=[dict(rid=10)])], references=dict(RefIds=[
            dict(rid=-2, type={'class': ''}),
            dict(rid=10, type={'class': 'ClientInteractiveMapElement'}, data={INTERACTIVE_ID: 542154, 'gfxId': 151657}),
            dict(rid=11, type={'class': 'ClientInteractiveMapAnimatedElement'}, data={INTERACTIVE_ID: 9, 'gfxId': 3, 'cellId': 31}),
            dict(rid=12, type={'class': 'ClientMapElement'}, data={'gfxId': 4})]))
        # A still element stands on the cell of the middleground entry that lists it.
        self.assertEqual(map_elements(new), [dict(e=9, c=31, g=3), dict(e=542154, c=272, g=151657)])

    def test_a_neighbour_s_element_takes_its_home_cell(self):
        # Client 3.6.10.11: oak 514613 stands on cell 221 of 188743683; 188744194 (up and to the right) and
        # 188744195 (to the right) draw it over their border, on cells clamped to 559 and to a row's start.
        maps = {'188743683': [dict(e=514613, c=221, g=652)], '188744194': [dict(e=514613, c=559, g=652)],
                '188744195': [dict(e=514613, c=210, g=652)], '9': [dict(e=77, c=559, g=1)]}
        positions = {('188743683', 514613): (408.5, 161.25), ('188744194', 514613): (-795.5, -698.75),
                     ('188744195', 514613): (-795.5, 161.25), ('9', 77): (64.5, -698.75)}
        self.assertEqual(element_copies.placement(-795.5, -698.75), (221, -1, 1, 559))
        self.assertEqual(element_copies.resolve(maps, positions), 3)
        self.assertEqual(maps['188743683'], [dict(e=514613, c=221, g=652)])
        self.assertEqual(maps['188744194'], [dict(e=514613, c=559, g=652, hc=221, h=188743683, dx=-1, dy=1)])
        self.assertEqual(maps['188744195'], [dict(e=514613, c=210, g=652, hc=221, h=188743683, dx=-1, dy=0)])
        # A copy whose home map does not list it: the cell under its drawn point there.
        self.assertEqual(maps['9'], [dict(e=77, c=559, g=1, hc=217, dx=0, dy=1)])
        # The positions come with the elements, from either map format.
        old = dict(mapData=dict(interactiveElements=[dict(rid=1)]), references=dict(RefIds=[dict(rid=1, data=dict(
            m_interactionId=5, cellId=559, gfxId=9, transform=dict(m31=-795.5, m32=-698.75)))]))
        self.assertEqual(map_positions(old), {5: (-795.5, -698.75)})
        new = dict(references=dict(RefIds=[dict(rid=11, type={'class': 'ClientInteractiveMapAnimatedElement'},
                                                data={INTERACTIVE_ID: 9, 'gfxId': 3, 'cellId': 31, 'position': dict(x=1, y=2)})]))
        self.assertEqual(map_positions(new), {9: (1.0, 2.0)})

    def test_the_world_graph_s_passages(self):
        def used(element, cell, criterion='', skill=184):
            return dict(type=world_graph.INTERACTIVE, skill=skill, criterion=criterion, cell=cell, element=element)
        edges = [(1, 2, [used(10, 100, 'Qa=1&Qa=1')]), (2, 1, [used(20, 201)]),
                 (1, 3, [used(11, 120, 'Qf=1', 459)]), (1, 4, [used(11, 120, 'Qf=2', 460), used(12, 140), used(13, 160)]), (1, 5, [used(13, 160)]),
                 (5, 6, [used(50, 300)]), (6, 5, [dict(type=world_graph.CELL, skill=-1, criterion='', cell=250, element=-1)])]
        elements = {'1': [dict(e=10, c=100, g=7), dict(e=11, c=120, g=8), dict(e=12, c=140, g=9), dict(e=13, c=160, g=9)],
                    '2': [dict(e=20, c=200, g=7)],
                    '5': [dict(e=50, c=300, g=9)], '6': [dict(e=60, c=250, g=3507)]}
        graph = world_graph.teleports(edges, elements, {'6': [250, 251, 264, 400]}, set(range(1, 7)), set(), '9.9')
        routes = {(r['sourceMapId'], r['elementId'], r['destinationMapId']): r for r in graph['routes']}
        self.assertEqual(sorted(routes), [(1, 10, 2), (1, 11, 3), (1, 11, 4), (1, 12, 4), (1, 13, 4), (1, 13, 5), (2, 20, 1), (5, 50, 6), (6, 60, 5)])
        # Arrival: the cell the way back leaves from; the criterion as the client writes it.
        self.assertEqual([routes[1, 10, 2][k] for k in ('destinationCellId', 'criterion', 'enabled', 'confidence')],
                         [201, 'Qa=1&Qa=1', True, 'reverse-element-approx'])
        self.assertEqual((routes[2, 20, 1]['sourceCellId'], routes[2, 20, 1]['graphCellId']), (200, 201))
        # One element, two destinations: both, when their criteria tell them apart, and neither otherwise.
        self.assertEqual([(r['enabled'], r['graphSkillId']) for r in (routes[1, 11, 3], routes[1, 11, 4])], [(True, 459), (True, 460)])
        self.assertEqual([(r['enabled'], r['confidence'], r['destinationCellId']) for r in (routes[1, 13, 4], routes[1, 13, 5])],
                         [(False, 'ambiguous', -1)] * 2)
        # Back by a star: the free walkable cell nearest it; and the star's own passage, type -1.
        self.assertEqual(routes[5, 50, 6]['destinationCellId'], 264)
        self.assertEqual([routes[6, 60, 5][k] for k in ('destinationCellId', 'interactiveType', 'confidence')],
                         [300, -1, 'cell-transition-approx'])
        # Nothing leads back from where 12 goes: one comes out in the middle.
        self.assertEqual([routes[1, 12, 4][k] for k in ('destinationCellId', 'confidence')], [world_graph.CENTRE, 'middle-of-the-map'])
        self.assertEqual([graph[k] for k in ('oneWayInDungeons', 'ambiguous', 'enabledRoutes')], [0, 2, 7])

    def test_a_shared_door_takes_the_transition_gated_to_its_own_map(self):
        # Pm is the map the player stands on (the Keleto canals hang every map's door on each map's element).
        self.assertEqual([world_graph.on_map(c, 8) for c in ('Pm=8', 'IS=0&IS=0&Pm=7', '(Pm=7|Pm=8)&Qf=1', 'Pm!8', 'SR=5', '')],
                         [True, False, None, False, None, None])

        def used(element, cell, criterion=''):
            return dict(type=world_graph.INTERACTIVE, skill=184, criterion=criterion, cell=cell, element=element)
        edges = [(7, 8, [used(70, 100, 'IS=0&Pm=7')]), (7, 9, [used(70, 100, 'Pm=10')]), (7, 11, [used(70, 100, 'SR=5')]),
                 (10, 9, [used(71, 200, 'Pm=10')]), (10, 8, [used(71, 200, 'Pm=7')]),
                 (8, 7, [used(80, 400)]), (9, 10, [used(90, 410)]), (9, 7, [used(91, 430, 'Pm=10')]), (11, 7, [used(110, 420)])]
        elements = {'7': [dict(e=70, c=100, g=5)], '10': [dict(e=71, c=200, g=5)], '8': [dict(e=80, c=400, g=5)],
                    '9': [dict(e=90, c=410, g=5), dict(e=91, c=430, g=5)], '11': [dict(e=110, c=420, g=5)]}
        graph = world_graph.teleports(edges, elements, {}, set(range(1, 12)), set(), '9.9')
        routes = {(r['sourceMapId'], r['elementId'], r['destinationMapId']): r for r in graph['routes']}
        # Another map's transition is neither a route (7 -> 9, 10 -> 8, 9 -> 7) nor a way back (9 -> 7 for 7 -> 9).
        self.assertEqual(sorted(routes), [(7, 70, 8), (7, 70, 11), (8, 80, 7), (9, 90, 10), (10, 71, 9), (11, 110, 7)])
        # The one gated to this map is enabled, criterion as written; what is left beside it stays ambiguous.
        self.assertEqual([routes[7, 70, 8][k] for k in ('enabled', 'confidence', 'criterion', 'destinationCellId')],
                         [True, 'reverse-element-approx', 'IS=0&Pm=7', 400])
        self.assertEqual([routes[7, 70, 11][k] for k in ('enabled', 'confidence')], [False, 'ambiguous'])
        self.assertTrue(routes[10, 71, 9]['enabled'])
        self.assertEqual([graph[k] for k in ('oneWayInDungeons', 'ambiguous', 'otherMapsTransitions', 'enabledRoutes')],
                         [0, 1, 3, 5])

    def test_a_challenge_says_what_its_criterion_asks_for(self):
        tables = Tables(challenges=({2: dict(nameId=1, descriptionId=2, incompatibleChallenges=[3], categoryId=3, completionCriterion='Ma=1',
                                             activationCriterion='GN<3,0&GM>0,77,1&GL>4,0&Gm=d&Gm=id,500')}, {}))
        self.assertEqual(catalogue.challenges(tables, {1: 'Duo', 2: 'Two'}), dict(challenges={'2': dict(
            name='Duo', description='Two', category=3, incompatible=[3], activation='GN<3,0&GM>0,77,1&GL>4,0&Gm=d&Gm=id,500',
            completion='Ma=1', dungeonOnly=True, monsters=[77], groupLevel=4)}))

    def test_travel_has_the_client_s_references_and_choices(self):
        option = dict(id=688, descriptionId=1, gfxId=0, rewardType=2)
        tables = Tables(mapreferences=({776: dict(mapId=243140612, cellId=286)}, {}),
                        choices=({112: dict(choiceNameId=8, duration=-1, options=[dict(option, rewardValue=907)])}, {}))
        self.assertEqual(catalogue.travel(tables, {}), dict(mapReferences={'776': dict(map=243140612, cell=286)}, choices={
            '112': dict(nameId=8, duration=-1, options=[dict(option, rewardValue='907')])}))

    def test_a_zaap_without_a_zaap_drawing_is_its_map_s_only_element(self):
        stops = [dict(id=81, mapId=5), dict(id=6, mapId=7), dict(id=8, mapId=9)]
        elements = {5: [dict(e=1, c=2, g=3)], 7: [dict(e=4, c=5, g=301199)], 9: [dict(e=6, c=7, g=8), dict(e=9, c=10, g=11)]}
        self.assertEqual(catalogue.zaap_overrides(stops, elements), {**known.ZAAPS, 5: 1})

    def test_only_the_version_vulbis_is_made_for_is_imported(self):
        with tempfile.TemporaryDirectory() as folder:
            client = Path(folder) / 'client'
            (client / 'Dofus_Data/StreamingAssets').mkdir(parents=True)
            (client / 'Dofus_Data/StreamingAssets/version').write_text('Version=9.9.9.9\n', encoding='utf-8')
            (client / 'Dofus_Data/globalgamemanagers').write_bytes(b'6000.3.16f1')
            with self.assertRaisesRegex(ValueError, 'version 9.9.9.9, and Vulbis is made for'):
                importer.build(client, Path(folder) / 'new', 'es')


if __name__ == '__main__':
    unittest.main()
