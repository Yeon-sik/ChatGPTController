using YeonsikPresence.ControlTower.Models;

namespace YeonsikPresence.ControlTower.Services;

public interface IWorkSource
{
    Task<IReadOnlyList<TaskSnapshot>> GetTasksAsync(
        CancellationToken cancellationToken = default);
}
