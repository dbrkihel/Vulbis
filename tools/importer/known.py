"""What the server needs and no table of the client says: a few numbers, each learnt by looking at the game."""

# An alliance's emblem is drawn on its prism with another skin: how much further on, by the emblem's id.
PRISM_SKINS = ((1, 104, 1026), (105, 108, 943), (109, 109, 170), (110, 154, 943), (156, 197, 942), (199, 250, 942), (260, 323, 933), (324, 324, 881),
               (328, 328, -1), (329, 419, 170), (421, 497, 170))

# The gates of the breeders' six paddocks: the map, the element and the cell each is on.
GATE_TYPE = 120
GATES = {1: (73532673, 540843, 89), 2: (73533185, 540844, 134), 3: (73533697, 540845, 103), 4: (73533441, 540846, 128),
         5: (73532929, 540847, 468), 6: (73532417, 540848, 405)}
RIDE_FORMULA = 111  # of the scripts, the one of a ride's level

# The nets that catch wild rides: the item, the spell it casts, which species it takes (None: any), how far around, and how many
# of each. Karnhell is a dragoturkey that is not named as the wild ones are.
DRAGOTURKEYS, SEEMYOOLS, RHINEETLES = 1, 2, 3
WILD = 'Wild '
ALSO_WILD = {6965: DRAGOTURKEYS}
NETS = ((32521, 32260, None, 0, 1),
        (32522, 32270, DRAGOTURKEYS, 3, 1), (32523, 32271, RHINEETLES, 3, 1), (32524, 32272, SEEMYOOLS, 3, 1),
        (32525, 32273, DRAGOTURKEYS, 0, 2), (32526, 32274, RHINEETLES, 0, 2), (32527, 32275, SEEMYOOLS, 0, 2),
        (32528, 32276, DRAGOTURKEYS, 3, 2), (32529, 32277, RHINEETLES, 3, 2), (32530, 32278, SEEMYOOLS, 3, 2))

# The room a guild hall is entered by, and the cell one arrives on.
HALL_ENTRANCE = 'Function Room'
HALL_CELLS = {1: 319, 4: 326, 5: 380, 6: 479, 7: 428, 8: 410, 9: 207}

# Zaaps drawn as something else: the temple of the alliances, and the guild halls of Bonta and Sufokia.
ZAAPS = {115083777: 481520, 217055492: 540446, 91889155: 540333}
