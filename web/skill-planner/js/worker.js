import { solveSkills, suggest } from './skills.js';
import { allowedLevels } from './arcana.js';
import { createMap, plan, most } from './boards.js';
import { SolverLimit } from './milp.js';

let catalog;
const maps = new Map();
function mapOf(job, boards) {
    const key = boards.join();
    if (!maps.has(key)) maps.set(key, createMap(catalog, catalog.classes.find(c => c.id === job).boards.filter(b => boards.includes(b.id))));
    return maps.get(key);
}

const tasks = {
    solve({ job, build, before }) {
        const solution = solveSkills(catalog, job, build);
        if (!solution) return { solution, suggestion: before ? suggest(catalog, job, before, build) : null };
        const wishes = Object.fromEntries(Object.entries(build.skills).filter(([, pin]) => pin.arcana !== undefined).map(([id, pin]) => [id, pin.arcana]));
        const allowed = allowedLevels(catalog, job, wishes);
        return allowed ? { solution, allowed } : { solution: null, suggestion: null };
    },
    maximum: ({ job, build, mode }) => solveSkills(catalog, job, build, mode),
    route: ({ job, boards, inputs, starts, seeds, rounds }) => plan(mapOf(job, boards), inputs, starts, seeds, rounds),
    most: ({ job, boards, inputs, key, board, starts }) => most(mapOf(job, boards), inputs, key, board, starts)
};

self.onmessage = ({ data }) => {
    if (data.catalog) { catalog = data.catalog; return; }
    try { self.postMessage({ id: data.id, result: tasks[data.task](data.input) }); }
    catch (error) { self.postMessage({ id: data.id, error: error instanceof SolverLimit ? 'limit' : String(error?.message ?? error) }); }
};
