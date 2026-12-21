namespace Booker.Application.Abstractions;

public static class UnitOfWorkExtensions
{
    /// <summary>
    /// Runs work in a transaction, or inside the one already open (the caller's transaction then decides). A failure
    /// rolls back everything the work did.
    /// </summary>
    public static async Task<T> InTransactionAsync<T>(this IUnitOfWork unitOfWork, Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(work);
        if (unitOfWork.IsActive)
        {
            return await work(cancellationToken).ConfigureAwait(false);
        }

        await unitOfWork.BeginAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        try
        {
            var result = await work(cancellationToken).ConfigureAwait(false);
            await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    public static Task InTransactionAsync(this IUnitOfWork unitOfWork, Func<CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(work);
        return unitOfWork.InTransactionAsync(async ct =>
        {
            await work(ct).ConfigureAwait(false);
            return true;
        }, cancellationToken);
    }
}
