"""The client's tables under the server's names, on rows with the form of client 3.8.4.9's; no client is needed."""
import unittest
from unittest import mock

import client_tables
from client_assets import map_geometry



class Texts(dict):
    def within(self, language):
        return self


TEXT = Texts({1: 'one', 2: 'two', 3: 'three'})


class ClientTableTests(unittest.TestCase):
    def make(self, name, tables):
        return client_tables.CATALOGUES[name](tables.__getitem__, TEXT)

    def test_a_set_of_paddock_tiers_climbs(self):
        tables = dict.fromkeys(('skills', 'rides', 'ridespecies', 'ridegauges', 'ridefoods', 'paddocks'), {})
        gauges = {1: dict(name='LOVE', tierMaxValues=[dict(tier=200, consumptionTick=40), dict(tier=80, consumptionTick=10)])}
        with mock.patch.multiple(client_tables, growth=lambda *_: {}, ride_experience=lambda *_: {}, wild_rides=lambda *_: {}):
            made = self.make('breeding.json', dict(tables, paddockgauges=gauges))
        self.assertEqual(made['paddockGauges'][0]['tiers'], [dict(max=80, consumptionTick=10), dict(max=200, consumptionTick=40)])

    def test_a_day_of_the_almanax_finds_its_quest_through_its_objective(self):
        made = self.make('almanax.json', dict(
            almanaxcalendars={1: dict(nameId=1, descId=2, npcId=1736, categoryId=12, bonusesIds=[368], dates=['01/09/*'], objectiveId=7515)},
            bonuses={368: dict(type=1, amount=100, criterionsIds=[1178])}, bonusescriterions={1178: dict(type=2, value=1030)},
            queststeps={20: dict(objectiveIds=[7514]), 21: dict(objectiveIds=[7515])}, quests={1340: dict(stepIds=[21]), 1341: dict(stepIds=[20])}))
        self.assertEqual(made['days']['1'], dict(bonuses=[dict(amount=100, criteria=[[2, 1030]], id=368, type=1)], category=12, dates=['01/09/*'],
                                                 description=2, name=1, objective=7515, quest=1340, saint=1736))

    def test_a_companions_numbers_are_the_ones_written_not_the_nearest_of_32_bits(self):
        made = self.make('companions.json', dict(
            companions={1: dict(nameId=1, look='{7531}', startingSpellLevelId=5, characteristics=[301], spells=[1189])},
            companioncharacteristics={301: dict(caracId=1, statPerLevelRange=[dict(values=[1.0, 6.0]), dict(values=[200.0, 0.028999999165534973])])},
            companionspells={1189: dict(spellId=24362, gradeByLevel='1,30;2,100')}))
        self.assertEqual(made[0]['characteristics'], [dict(carac=1, ranges=[[1.0, 6.0], [200.0, 0.029]])])
        self.assertEqual(made[0]['spells'], [dict(spell=24362, grades=[[1, 30], [2, 100]])])

    def test_a_cell_is_of_the_middle_or_of_the_border(self):
        cell = dict(mov=1, farmCell=0, havenbagCell=0, los=1, red=0, blue=0)
        row = dict(id=1, cellsData=[dict(cell, cellNumber=n) for n in (0, 86, 97, 98)] + [dict(cell, cellNumber=87, mov=0)],
                   rightNeighbourId=0, bottomNeighbourId=0, leftNeighbourId=0, topNeighbourId=0)
        made = map_geometry(row)
        self.assertEqual((made['walk'], made['edge'], made['fight']), ([86], [0, 97, 98], [0, 86, 97, 98]))


if __name__ == '__main__':
    unittest.main()
