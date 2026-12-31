import { listTasks } from './generated/api';
import type { TaskView } from './generated/model';

/** Progress is a sum over all tasks. The first page alone would show too little work. */
export async function listAllTasks(workspace: string, run: string, signal?: AbortSignal): Promise<TaskView[]> {
  const tasks: TaskView[] = [];
  let cursor: string | undefined;
  do {
    const page = await listTasks(workspace, run, { limit: 200, cursor }, { signal });
    tasks.push(...page.items);
    cursor = page.nextCursor ?? undefined;
  } while (cursor);
  return tasks;
}
