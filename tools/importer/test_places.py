"""The rules that say what stands where, on small worlds made here; no client is needed."""
import unittest

import looks
import people
import places


def ground(*elements, walk=range(200, 360), drawn=(), red=(), blue=()):
    return dict(elements=[dict(e=e, c=c, g=g) for e, c, g in elements], moving=set(), drawn=dict.fromkeys(drawn, 1),
                walk=list(walk), edge=[], red=list(red), blue=list(blue))


def place(subarea=1, name=0, x=0, y=0, world=1, flags=0):
    return dict(subAreaId=subarea, nameId=name, posX=x, posY=y, worldMap=world, m_flags=flags)


def world(maps, info, text=None, **tables):
    tables = dict(dict(mapsinformation=info, subareas={1: dict(areaId=1, level=50), 2: dict(areaId=2, level=80)}, hints={}), **tables)
    return places.World(tables.__getitem__, text or {}, dict(maps={str(key): row for key, row in maps.items()}))


class PlaceTests(unittest.TestCase):
    def test_a_look_is_read_with_its_colours_in_either_writing(self):
        self.assertEqual(places.look_of('{639||1=16772045,2=#ffa11f|120}'), (639, {1: 16772045, 2: 0xffa11f}, 120))
        self.assertEqual(places.look_of('{639}'), (639, {}, 0))

    def test_an_anomaly_opens_where_a_vestige_stands_out_of_doors(self):
        vestige = (1, 300, places.VESTIGE)
        made = places.anomalies(world({10: ground(vestige), 11: ground(vestige), 12: ground()},
                                      {10: place(2), 11: place(1, world=-1), 12: place(1)}))
        self.assertEqual(made, dict(anomalies=[dict(map=10, subarea=2, level=80)]))

    def test_a_hunt_names_what_is_drawn_on_the_map(self):
        made = places.hunt_landmarks(world({10: ground(drawn=(5, 6)), 11: ground(drawn=(9,)), 12: ground(drawn=(5,))},
                                           {10: place(), 11: place(), 12: place(world=-1)}), {'77': [5, 6], '78': [6]})
        self.assertEqual(list(made['maps']), [10])
        self.assertIn(78, made['maps'][10])

    def test_a_dungeon_room_is_fought_on_the_arena_of_its_subarea(self):
        made = places.boards(world({100: ground(drawn=(5,)), 104: ground(drawn=(5,), red=(1,), blue=(2,))},
                                   {100: place(), 104: place(flags=places.ARENA)}, dungeons={1: dict(mapIds=[100])}))
        self.assertEqual([(row['room'], row['board'], row['red'], row['blue']) for row in made['rooms']], [(100, 104, [1], [2])])


class PeopleTests(unittest.TestCase):
    def standing(self, written=(), begins=''):
        quest = dict(id=1, stepIds=[2], startPosition=[dict(npcId=7, mapId=10)], startCriterion=begins)
        sent = dict(typeId=1, parameters=dict(parameter0=8), mapId=11, stepId=2)
        return people.placements(world({10: ground((1, 300, 5)), 11: ground()}, {10: place(), 11: place()},
                                       npcs={7: {}, 8: {}}, quests={1: quest}, questobjectives={3: sent}), written)['spawns']

    def test_who_gives_a_quest_and_whom_it_sends_you_to_stand_on_their_maps(self):
        made = {row['npc']: row for row in self.standing()}
        self.assertEqual({npc: row['map'] for npc, row in made.items()}, {7: 10, 8: 11})
        self.assertNotEqual(made[7]['cell'], 300)

    def test_who_only_gives_quests_comes_when_one_can_be_begun(self):
        row = next(row for row in self.standing(begins='Qf=5') if row['npc'] == 7)
        self.assertEqual(row['criterion'], '(Qf=5)|Qa=1|Qf=1')

    def test_whoever_is_placed_by_hand_is_left_there(self):
        self.assertEqual([row['npc'] for row in self.standing([dict(npc=7, map=12, cell=250)])], [8])


class LookTests(unittest.TestCase):
    def test_items_take_the_looks_of_their_colours_in_order(self):
        red, green, blue = (([level], [1.0]) for level in (0, 1, 2))
        self.assertEqual(looks.match([(50, red), (51, green), (52, blue)], {900: red, 901: green, 902: blue}), {50: 900, 51: 901, 52: 902})


if __name__ == '__main__':
    unittest.main()
