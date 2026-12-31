using API.Data;
using Microsoft.EntityFrameworkCore;

namespace API.Services.Common
{
    /// <summary>
    /// Atomic stock mutations issued as a single conditional UPDATE so concurrent
    /// operations cannot lose updates or leave StockActual below zero.
    /// ExecuteUpdate bypasses the EF change tracker: never combine these calls with
    /// in-memory StockActual edits on tracked entities in the same context.
    /// </summary>
    public static class StockAtomico
    {
        /// <summary>
        /// Decrements stock only when the product belongs to the business and has at least
        /// <paramref name="cantidad"/> units. Callers skip services when applicable.
        /// Returns false when no row matched (insufficient stock).
        /// </summary>
        public static async Task<bool> DescontarAsync(
            AppDbContext context,
            int negocioId,
            int productoId,
            int cantidad,
            CancellationToken ct = default)
        {
            var afectadas = await context.Productos
                .Where(p => p.Id == productoId
                            && p.Id_negocio == negocioId
                            && p.StockActual >= cantidad)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.StockActual, p => p.StockActual - cantidad),
                    ct);

            return afectadas == 1;
        }

        /// <summary>
        /// Increments stock atomically. Returns the number of affected rows (0 when the
        /// product does not exist in the business).
        /// </summary>
        public static Task<int> SumarAsync(
            AppDbContext context,
            int negocioId,
            int productoId,
            int cantidad,
            CancellationToken ct = default)
        {
            return context.Productos
                .Where(p => p.Id == productoId && p.Id_negocio == negocioId)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.StockActual, p => p.StockActual + cantidad),
                    ct);
        }

        /// <summary>
        /// Applies a manual delta only when the resulting stock is not negative, and records
        /// the modifier user in the same UPDATE. Returns 0 when no row matched (insufficient
        /// stock or product not found).
        /// </summary>
        public static Task<int> AjustarAsync(
            AppDbContext context,
            int negocioId,
            int productoId,
            int delta,
            int usuarioModificadorId,
            CancellationToken ct = default)
        {
            return context.Productos
                .Where(p => p.Id == productoId
                            && p.Id_negocio == negocioId
                            && p.StockActual + delta >= 0)
                .ExecuteUpdateAsync(
                    s => s
                        .SetProperty(p => p.StockActual, p => p.StockActual + delta)
                        .SetProperty(p => p.IdUsuarioModificador, usuarioModificadorId),
                    ct);
        }

        /// <summary>
        /// Sets stock only if it still equals <paramref name="stockEsperado"/> (optimistic
        /// guard for direct admin edits). Returns false when stock changed concurrently.
        /// </summary>
        public static async Task<bool> FijarSiSinCambiosAsync(
            AppDbContext context,
            int negocioId,
            int productoId,
            int stockEsperado,
            int stockNuevo,
            CancellationToken ct = default)
        {
            var afectadas = await context.Productos
                .Where(p => p.Id == productoId
                            && p.Id_negocio == negocioId
                            && p.StockActual == stockEsperado)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(p => p.StockActual, stockNuevo),
                    ct);

            return afectadas == 1;
        }

        /// <summary>
        /// Reads the current stock from the database (bypasses tracked entities), so
        /// audit values reflect the committed state inside the caller's transaction.
        /// </summary>
        public static Task<int?> ObtenerStockAsync(
            AppDbContext context,
            int negocioId,
            int productoId,
            CancellationToken ct = default)
        {
            return context.Productos
                .Where(p => p.Id == productoId && p.Id_negocio == negocioId)
                .Select(p => (int?)p.StockActual)
                .FirstOrDefaultAsync(ct);
        }
    }
}
