// Stigma skills beside the plan: levels 0 to 20 paid with shards. No calculation of the planner reads them.

/** Nobody can own more Stigma shards at the moment; the app uses the same limit (StigmaCatalog.MaximumShards). */
export const MAXIMUM_SHARDS = 390;
/** The Stigma skills of a class in the order of the game. */
export const stigmaOf = (catalog, job) => catalog.stigma.skills.filter(skill => skill.class === job);
export const maximumLevel = catalog => catalog.stigma.costs.length;
/** All shards from level 0 up to a level. */
export const shardsOf = (catalog, level) => catalog.stigma.costs.slice(0, level).reduce((sum, cost) => sum + cost, 0);
/** Combat score above level 0 as in the app (StigmaCatalog.Score): measured on three Cleric skills, assumed for the others. */
export function scoreOf(catalog, level) {
    const marks = Math.floor(level / 5);
    return 100 * shardsOf(catalog, level) + 250 * marks * (marks + 1);
}
export const spentShards = (catalog, levels) => Object.values(levels).reduce((sum, level) => sum + shardsOf(catalog, level), 0);
/** The highest level while every other skill keeps its level. */
export function affordable(catalog, levels, id) {
    const left = MAXIMUM_SHARDS - spentShards(catalog, { ...levels, [id]: 0 });
    let level = 0;
    while (level < maximumLevel(catalog) && shardsOf(catalog, level + 1) <= left) level++;
    return level;
}
/** The levels after a change; more than the shards allow becomes the highest possible level, 0 removes the target. */
export function withLevel(catalog, levels, id, level) {
    const next = { ...levels }, old = levels[id] ?? 0;
    const value = Math.min(Math.max(level ?? 0, 0), Math.max(affordable(catalog, levels, id), old));
    if (value > 0) next[id] = value; else delete next[id];
    return next;
}
