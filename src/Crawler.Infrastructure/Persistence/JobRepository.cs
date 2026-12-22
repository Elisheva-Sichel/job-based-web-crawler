using Crawler.Domain;
using Crawler.Domain.Jobs;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

internal sealed class JobRepository(CrawlerDbContext db) : IJobRepository
{
    public async Task AddAsync(CrawlJob job, CancellationToken ct)
    {
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
    }

    public Task<CrawlJob?> GetAsync(Guid jobId, CancellationToken ct) =>
        db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);

    public async Task SaveAsync(CrawlJob job, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            db.Entry(job).State = EntityState.Detached;
            throw new ConcurrencyConflictException($"Job {job.Id} was changed by someone else.", ex);
        }
    }

    public async Task<PagedResult<CrawlJob>> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        var query = db.Jobs.AsNoTracking();

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<CrawlJob>(items, page, pageSize, total);
    }

    public Task UpdateProgressAsync(Guid jobId, int pagesDiscovered, int pagesProcessed, CancellationToken ct) =>
        db.Jobs
            .Where(j => j.Id == jobId && j.Status == JobStatus.Running)
            .ExecuteUpdateAsync(set => set
                .SetProperty(j => j.PagesDiscovered, j => Math.Max(j.PagesDiscovered, pagesDiscovered))
                .SetProperty(j => j.PagesProcessed, j => Math.Max(j.PagesProcessed, Math.Min(pagesProcessed, pagesDiscovered))),
                ct);
}
