-- What a world is made of, as DatabaseManager reads it. Every other table is the server's own to create.
CREATE TABLE ItemTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Type INTEGER, Data TEXT);
CREATE TABLE ItemEffects (Rid INTEGER PRIMARY KEY, EffectId INTEGER, DiceNum INTEGER, DiceSide INTEGER, Value INTEGER);
CREATE TABLE MonsterTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Look TEXT, Data TEXT);
CREATE TABLE Monsters (Id INTEGER PRIMARY KEY, NameId INTEGER, Look TEXT, Grades TEXT, Spells TEXT DEFAULT '[]');
CREATE TABLE NpcTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Look TEXT, Data TEXT);
CREATE TABLE Effects (
    Id INTEGER PRIMARY KEY, Characteristic INTEGER, ElementId INTEGER, Category INTEGER, BonusType INTEGER, Boost INTEGER, Active INTEGER,
    UseDice INTEGER, UseInFight INTEGER, IsInPercent INTEGER, ForceMinMax INTEGER, EffectPriority INTEGER, DescriptionId INTEGER, Description TEXT);

CREATE TABLE SpellTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Data TEXT);
CREATE TABLE Spells (Id INTEGER PRIMARY KEY, NameId INTEGER, DescriptionId INTEGER, IconId INTEGER, TypeId INTEGER);
CREATE TABLE SpellVariants (BreedId INTEGER PRIMARY KEY, SpellIdsJson TEXT);
CREATE TABLE SpellLevels (
    Id INTEGER PRIMARY KEY, SpellId INTEGER, Grade INTEGER, MinPlayerLevel INTEGER, APCost INTEGER, MinRange INTEGER, MaxRange INTEGER,
    CastInLine INTEGER, MaxCastPerTurn INTEGER, MaxCastPerTarget INTEGER, EffectsJson TEXT, Flags INTEGER DEFAULT 0,
    CastInDiagonal INTEGER DEFAULT 0, CastTestLos INTEGER DEFAULT 1, NeedFreeCell INTEGER DEFAULT 0, NeedTakenCell INTEGER DEFAULT 0,
    HideEffects INTEGER DEFAULT 0, CriticalHitProbability INTEGER DEFAULT 0, InitialCooldown INTEGER DEFAULT 0, GlobalCooldown INTEGER DEFAULT 0,
    MinCastInterval INTEGER DEFAULT 0, MaxStack INTEGER DEFAULT 0, SpellBreed INTEGER DEFAULT 0, StatesCriterion TEXT, CriticalEffectsJson TEXT,
    IgnorePrisonGlyph INTEGER NOT NULL DEFAULT 0);
CREATE INDEX idx_spelllevels_hechizo ON SpellLevels(SpellId, Grade);
CREATE INDEX idx_spelllevels_nivel ON SpellLevels(SpellId, MinPlayerLevel);

CREATE TABLE MapTemplates (Id INTEGER PRIMARY KEY, SubAreaId INTEGER, Data TEXT);
CREATE TABLE MapPositions (MapId INTEGER PRIMARY KEY, PosX INTEGER, PosY INTEGER, SubAreaId INTEGER, Outdoor INTEGER, Name TEXT);
CREATE TABLE MapScrolls (MapId INTEGER PRIMARY KEY, RightMapId INTEGER, BottomMapId INTEGER, LeftMapId INTEGER, TopMapId INTEGER);
CREATE TABLE MapSubareas (MapId INTEGER PRIMARY KEY, SubAreaId INTEGER);
CREATE INDEX IX_MapSubareas_SubAreaId ON MapSubareas(SubAreaId);
CREATE TABLE SubAreaTemplates (Id INTEGER PRIMARY KEY, AreaId INTEGER, Data TEXT);
CREATE TABLE Subareas (Id INTEGER PRIMARY KEY, Monsters TEXT);

CREATE TABLE Jobs (Id INTEGER PRIMARY KEY, NameId INTEGER NOT NULL, IconId INTEGER NOT NULL, HasLegendaryCraft INTEGER NOT NULL DEFAULT 0);
CREATE TABLE Skills (
    Id INTEGER PRIMARY KEY, NameId INTEGER NOT NULL, ParentJobId INTEGER NOT NULL, ElementActionId INTEGER NOT NULL, LevelMin INTEGER NOT NULL,
    GatheredResourceItem INTEGER NOT NULL, Cursor INTEGER NOT NULL, Range INTEGER NOT NULL, UseAnimation TEXT NOT NULL DEFAULT '',
    UseRangeInClient INTEGER NOT NULL DEFAULT 0, ClientDisplay INTEGER NOT NULL DEFAULT 0, AvailableInHouse INTEGER NOT NULL DEFAULT 0,
    AllowMarking INTEGER NOT NULL DEFAULT 0, IsForgemagus INTEGER NOT NULL DEFAULT 0, FOREIGN KEY (ParentJobId) REFERENCES Jobs(Id));
CREATE INDEX IX_Skills_ParentJobId ON Skills(ParentJobId);
CREATE INDEX IX_Skills_ElementActionId ON Skills(ElementActionId);
CREATE TABLE SkillCraftableItems (
    SkillId INTEGER NOT NULL, ItemId INTEGER NOT NULL, Position INTEGER NOT NULL, PRIMARY KEY (SkillId, Position),
    FOREIGN KEY (SkillId) REFERENCES Skills(Id) ON DELETE CASCADE);
CREATE TABLE SkillModifiableItemTypes (
    SkillId INTEGER NOT NULL, ItemTypeId INTEGER NOT NULL, Position INTEGER NOT NULL, PRIMARY KEY (SkillId, Position),
    FOREIGN KEY (SkillId) REFERENCES Skills(Id) ON DELETE CASCADE);
CREATE TABLE Recipes (
    ResultId INTEGER PRIMARY KEY, ResultNameId INTEGER NOT NULL, ResultTypeId INTEGER NOT NULL, ResultLevel INTEGER NOT NULL, JobId INTEGER NOT NULL,
    SkillId INTEGER NOT NULL, FOREIGN KEY (JobId) REFERENCES Jobs(Id), FOREIGN KEY (SkillId) REFERENCES Skills(Id));
CREATE INDEX IX_Recipes_JobId ON Recipes(JobId);
CREATE INDEX IX_Recipes_SkillId ON Recipes(SkillId);
CREATE TABLE RecipeIngredients (
    ResultId INTEGER NOT NULL, Position INTEGER NOT NULL, IngredientId INTEGER NOT NULL, Quantity INTEGER NOT NULL, PRIMARY KEY (ResultId, Position),
    FOREIGN KEY (ResultId) REFERENCES Recipes(ResultId) ON DELETE CASCADE);
CREATE INDEX IX_RecipeIngredients_IngredientId ON RecipeIngredients(IngredientId);
CREATE TABLE Translations (Key TEXT PRIMARY KEY, Text TEXT);
