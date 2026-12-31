using API.Models;
using Microsoft.EntityFrameworkCore;

namespace API.Data
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
        {
        }
        public DbSet<Negocio> Negocios { get; set; }
        public DbSet<Producto> Productos { get; set; }
        public DbSet<Venta> Ventas { get; set; }
        public DbSet<Pago> Pagos { get; set; }
        public DbSet<DetalleVenta> DetallesVenta { get; set; }
        public DbSet<Usuario> Usuarios { get; set; }
        public DbSet<Cliente> Clientes { get; set; }
        public DbSet<Proveedor> Proveedores { get; set; }
        public DbSet<Categoria> Categorias { get; set; }
        public DbSet<Compra> Compras { get; set; }
        public DbSet<DetalleCompra> DetallesCompra { get; set; }
        public DbSet<MovimientoStock> MovimientosStock { get; set; }
        public DbSet<Carrito> Carritos { get; set; }
        public DbSet<Factura> Facturas { get; set; }
        public DbSet<Presupuesto> Presupuestos { get; set; }
        public DbSet<DetallePresupuesto> DetallesPresupuesto { get; set; }

        // --- CAJA ---
        public DbSet<Caja> Cajas { get; set; }
        public DbSet<MovimientoCaja> MovimientosCaja { get; set; }

        // --- SAAS / Suscripciones ---
        public DbSet<Plan> Planes { get; set; }
        public DbSet<Suscripcion> Suscripciones { get; set; }
        public DbSet<PagoSuscripcion> PagosSuscripcion { get; set; }
        public DbSet<MetricaUso> MetricasUso { get; set; }
        public DbSet<SuperAdmin> SuperAdmins { get; set; }
        
        // --- AUDITORÍA ---
        public DbSet<Auditoria> Auditorias { get; set; }

        // --- CARRITO INTERNO ---
        public DbSet<CarritoInterno> CarritosInternos { get; set; }
        public DbSet<CarritoInternoItem> CarritosInternosItems { get; set; }

        // --- REFRESH TOKEN ---
        public DbSet<RefreshToken> RefreshTokens { get; set; }

        protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        {
            configurationBuilder.Properties<DateTime>()
                .HaveColumnType("timestamp with time zone"); // Configura el tipo de dato para DateTime en PostgreSQL
        }

        /// <summary>
        /// La configuración adicional es para el método de borrado, algunos en cascada o por defecto, 
        /// y otros con restricción para evitar la eliminación de registros relacionados. 
        /// Esto es importante para mantener la integridad de los datos y evitar la eliminación accidental 
        /// de registros relacionados que podrían afectar la consistencia de la base de datos.
        /// </summary>
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            // Configuración adicional si es necesario

            // --- NEGOCIO ---
            // Punto de enfoque de la portada: centrado por defecto para negocios existentes.
            modelBuilder.Entity<Negocio>()
                .Property(n => n.BannerPositionX)
                .HasDefaultValue(50);
            modelBuilder.Entity<Negocio>()
                .Property(n => n.BannerPositionY)
                .HasDefaultValue(50);
            /// <summary>
            /// Regla General: Evitar borrados en cascada para mantener el historial contable.
            /// </summary>
            // --- VENTA ---
            modelBuilder.Entity<Venta>()
                .HasOne(v => v.Cliente)
                .WithMany(c => c.Ventas)
                .HasForeignKey(v => v.IdCliente)
                .OnDelete(DeleteBehavior.Restrict); // No borrar la venta si el cliente es borrado.

            modelBuilder.Entity<Venta>()
                .HasOne(v => v.Usuario)
                .WithMany(u => u.Ventas)
                .HasForeignKey(v => v.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict); // No borrar la venta si el usuario es borrado, para auditoría y mantener quién vendió.

            // --- COMPRA ---
            modelBuilder.Entity<Compra>()
                .HasOne(c => c.Usuario)
                .WithMany(u => u.Compras)
                .HasForeignKey(c => c.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict); // No borrar la compra si el usuario es borrado, para auditoría y mantener quién compró.

            modelBuilder.Entity<Compra>()
                .HasOne(c => c.Proveedor)
                .WithMany(p => p.Compras)
                .HasForeignKey(c => c.IdProveedor)
                .OnDelete(DeleteBehavior.Restrict); // No borrar la compra si el proveedor es borrado, para mantener el historial de compras de ese proveedor.

            // --- PRESUPUESTO ---
            modelBuilder.Entity<Presupuesto>()
                .HasOne(p => p.Cliente)
                .WithMany(c => c.Presupuestos)
                .HasForeignKey(p => p.IdCliente)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el presupuesto si el cliente es borrado.

            modelBuilder.Entity<Presupuesto>()
                .HasOne(p => p.Usuario)
                .WithMany(u => u.Presupuestos)
                .HasForeignKey(p => p.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el presupuesto si el usuario es borrado, para mantener quién hizo el presupuesto.

            // --- PRODUCTOS --- (Núcleo del historial)
            /// <summary>
            /// Evitamos que al borrar un producto desaparezcan sus registros históricos.
            /// </summary>
            modelBuilder.Entity<DetalleVenta>()
                .HasOne(d => d.Producto)
                .WithMany(p => p.DetallesVenta)
                .HasForeignKey(d => d.IdProducto)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el detalle de venta si el producto es borrado, para mantener el historial de ventas de ese producto.

            modelBuilder.Entity<DetalleCompra>()
                .HasOne(d => d.Producto)
                .WithMany(p => p.DetallesCompra)
                .HasForeignKey(d => d.IdProducto)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el detalle de compra si el producto es borrado, para mantener el historial de compras de ese producto.

            modelBuilder.Entity<MovimientoStock>()
                .HasOne(m => m.Producto)
                .WithMany(p => p.MovimientosStock)
                .HasForeignKey(m => m.IdProducto)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el movimiento de stock si el producto es borrado, para mantener el historial de movimientos de ese producto.

            modelBuilder.Entity<DetallePresupuesto>()
                .HasOne(d => d.Presupuesto)
                .WithMany(p => p.DetallesPresupuesto)
                .HasForeignKey(d => d.IdPresupuesto)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el detalle de presupuesto si el presupuesto es borrado, para mantener el historial de presupuestos de ese producto.

            modelBuilder.Entity<DetallePresupuesto>()
                .HasOne(d => d.Producto)
                .WithMany(p => p.DetallesPresupuesto)
                .HasForeignKey(d => d.IdProducto)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el detalle de presupuesto si el producto es borrado, para mantener el historial de presupuestos de ese producto.

            // --- MOVIMIENTOS DE STOCK ---
            /// <summary>
            /// No se debe borrar un movimiento de stock, esto es una auditoría estricta.
            /// </summary>
            modelBuilder.Entity<MovimientoStock>()
                .HasOne(m => m.Usuario)
                .WithMany(u => u.MovimientosStock)
                .HasForeignKey(m => m.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el movimiento de stock si el usuario es borrado, para mantener el historial de quién realizó cada movimiento de stock.

            /// <summary>
            /// Las relaciones con Venta y Compra son opcionales (pueden ser null), pero si existen, aplicamos la restricción.
            /// </summary>
            modelBuilder.Entity<MovimientoStock>()
                .HasOne(m => m.Venta)
                .WithMany(v => v.MovimientosStock)
                .HasForeignKey(m => m.IdVenta)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el movimiento de stock si la venta es borrada, para mantener el historial de movimientos relacionados con esa venta.

            modelBuilder.Entity<MovimientoStock>()
                .HasOne(m => m.Compra)
                .WithMany(c => c.MovimientosStock)
                .HasForeignKey(m => m.IdCompra)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el movimiento de stock si la compra es borrada, para mantener el historial de movimientos relacionados con esa compra.

            modelBuilder.Entity<MovimientoStock>()
                .HasOne(m => m.Negocio)
                .WithMany()
                .HasForeignKey(m => m.Id_negocio)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el movimiento de stock si el negocio es borrado, para mantener el historial.

            // --- FACTURACIÓN ---
            modelBuilder.Entity<Factura>()
                .HasOne(f => f.Venta)
                .WithOne(v => v.Factura)
                .HasForeignKey<Factura>(f => f.IdVenta)
                .OnDelete(DeleteBehavior.Restrict); // No borrar la factura si la venta es borrada, para mantener el historial de facturación de esa venta.

            // --- CATEGORIA ---
            modelBuilder.Entity<Producto>()
                .HasOne(p => p.Categoria)
                .WithMany(c => c.Productos)
                .HasForeignKey(p => p.IdCategoria)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el producto si la categoría es borrada, para mantener el historial de productos de esa categoría.

            // Red de seguridad: el stock nunca puede quedar negativo. Las operaciones ya usan
            // UPDATE condicionales atómicos; el CHECK protege ante cualquier escritura futura.
            modelBuilder.Entity<Producto>()
                .ToTable(t => t.HasCheckConstraint("CK_producto_stock_no_negativo", "\"StockActual\" >= 0"));

            // Índice único para CodigoBusqueda por negocio
            modelBuilder.Entity<Producto>()
                .HasIndex(p => new { p.CodigoBusqueda, p.Id_negocio })
                .IsUnique()
                .HasFilter("[CodigoBusqueda] IS NOT NULL"); // Solo aplica cuando CodigoBusqueda no es null

            // --- PAGOS ---
            /// <summary>
            /// Si borramos una venta, normalmente si se deben borrar sus pagos con Cascade, porque no existe un pago sin venta.
            /// Pero por seguridad contable, se prefiere Restrict.
            /// </summary>
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Venta)
                .WithMany(v => v.Pagos)
                .HasForeignKey(p => p.IdVenta)
                .OnDelete(DeleteBehavior.Restrict); // No borrar el pago si la venta es borrada, para mantener el historial de pagos relacionados con esa venta.

            // Pago -> Usuario (quién cobró; nullable para pagos legacy)
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Usuario)
                .WithMany()
                .HasForeignKey(p => p.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict);

            // Pago -> Caja (dónde se cobró; nullable para pagos legacy)
            modelBuilder.Entity<Pago>()
                .HasOne(p => p.Caja)
                .WithMany()
                .HasForeignKey(p => p.IdCaja)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Pago>().HasIndex(p => p.IdUsuario);
            modelBuilder.Entity<Pago>().HasIndex(p => p.IdCaja);

            // Venta -> Caja (caja en la que se devengó; nullable para ventas legacy)
            modelBuilder.Entity<Venta>()
                .HasOne(v => v.Caja)
                .WithMany()
                .HasForeignKey(v => v.IdCaja)
                .OnDelete(DeleteBehavior.Restrict);

            modelBuilder.Entity<Venta>().HasIndex(v => v.IdCaja);

            // --- SAAS / SUSCRIPCIONES ---
            // Plan - Suscripcion
            modelBuilder.Entity<Suscripcion>()
                .HasOne(s => s.Plan)
                .WithMany(p => p.Suscripciones)
                .HasForeignKey(s => s.IdPlan)
                .OnDelete(DeleteBehavior.Restrict);

            // Negocio - Suscripcion
            modelBuilder.Entity<Suscripcion>()
                .HasOne(s => s.Negocio)
                .WithMany(n => n.Suscripciones)
                .HasForeignKey(s => s.Id_negocio)
                .OnDelete(DeleteBehavior.Cascade);

            // Suscripcion - PagoSuscripcion
            modelBuilder.Entity<PagoSuscripcion>()
                .HasOne(p => p.Suscripcion)
                .WithMany(s => s.Pagos)
                .HasForeignKey(p => p.IdSuscripcion)
                .OnDelete(DeleteBehavior.Restrict);

            // Negocio - MetricaUso
            modelBuilder.Entity<MetricaUso>()
                .HasOne(m => m.Negocio)
                .WithMany()
                .HasForeignKey(m => m.Id_negocio)
                .OnDelete(DeleteBehavior.Cascade);

            // --- CAJA ---
            // Caja -> UsuarioApertura
            modelBuilder.Entity<Caja>()
                .HasOne(c => c.UsuarioApertura)
                .WithMany(u => u.CajasAbiertas)
                .HasForeignKey(c => c.Id_usuario_apertura)
                .OnDelete(DeleteBehavior.Restrict);

            // Caja -> UsuarioCierre (nullable)
            modelBuilder.Entity<Caja>()
                .HasOne(c => c.UsuarioCierre)
                .WithMany(u => u.CajasCerradas)
                .HasForeignKey(c => c.Id_usuario_cierre)
                .OnDelete(DeleteBehavior.Restrict);

            // Caja -> Negocio
            modelBuilder.Entity<Caja>()
                .HasOne(c => c.Negocio)
                .WithMany(n => n.Cajas)
                .HasForeignKey(c => c.Id_negocio)
                .OnDelete(DeleteBehavior.Restrict);

            // Índice único parcial: solo una caja abierta por negocio
            // Postgres requires double-quoted identifiers; SQL Server uses [Estado].
            // Keep Postgres-compatible filter. If migrating from SQL Server, regenerate migration.
            modelBuilder.Entity<Caja>()
                .HasIndex(c => new { c.Id_negocio, c.Estado })
                .IsUnique()
                .HasFilter("\"Estado\" = 'Abierta'");

            // MovimientoCaja -> Caja
            modelBuilder.Entity<MovimientoCaja>()
                .HasOne(m => m.Caja)
                .WithMany(c => c.Movimientos)
                .HasForeignKey(m => m.Id_caja)
                .OnDelete(DeleteBehavior.Restrict); // No borrar movimiento si la caja es borrada

            // MovimientoCaja -> Negocio
            modelBuilder.Entity<MovimientoCaja>()
                .HasOne(m => m.Negocio)
                .WithMany()
                .HasForeignKey(m => m.Id_negocio)
                .OnDelete(DeleteBehavior.Restrict);

            // MovimientoCaja -> Usuario
            modelBuilder.Entity<MovimientoCaja>()
                .HasOne(m => m.Usuario)
                .WithMany(u => u.MovimientosCaja)
                .HasForeignKey(m => m.Id_usuario)
                .OnDelete(DeleteBehavior.Restrict);

            // --- AUDITORÍA: IdUsuarioModificador ---
            // Venta -> UsuarioModificador
            modelBuilder.Entity<Venta>()
                .HasOne(v => v.UsuarioModificador)
                .WithMany()
                .HasForeignKey(v => v.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // Compra -> UsuarioModificador
            modelBuilder.Entity<Compra>()
                .HasOne(c => c.UsuarioModificador)
                .WithMany()
                .HasForeignKey(c => c.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // Producto -> UsuarioModificador
            modelBuilder.Entity<Producto>()
                .HasOne(p => p.UsuarioModificador)
                .WithMany()
                .HasForeignKey(p => p.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // Presupuesto -> UsuarioModificador
            modelBuilder.Entity<Presupuesto>()
                .HasOne(p => p.UsuarioModificador)
                .WithMany()
                .HasForeignKey(p => p.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // Caja -> UsuarioModificador
            modelBuilder.Entity<Caja>()
                .HasOne(c => c.UsuarioModificador)
                .WithMany()
                .HasForeignKey(c => c.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // Usuario -> UsuarioCreador (self-referencing)
            modelBuilder.Entity<Usuario>()
                .HasOne(u => u.UsuarioCreador)
                .WithMany()
                .HasForeignKey(u => u.IdUsuarioCreador)
                .OnDelete(DeleteBehavior.Restrict);

            // Usuario -> UsuarioModificador (self-referencing)
            modelBuilder.Entity<Usuario>()
                .HasOne(u => u.UsuarioModificador)
                .WithMany()
                .HasForeignKey(u => u.IdUsuarioModificador)
                .OnDelete(DeleteBehavior.Restrict);

            // --- CARRITO INTERNO ---
            // CarritoInterno -> Negocio
            modelBuilder.Entity<CarritoInterno>()
                .HasOne(c => c.Negocio)
                .WithMany()
                .HasForeignKey(c => c.IdNegocio)
                .OnDelete(DeleteBehavior.Restrict);

            // CarritoInterno -> Usuario (vendedor)
            modelBuilder.Entity<CarritoInterno>()
                .HasOne(c => c.Usuario)
                .WithMany()
                .HasForeignKey(c => c.IdUsuario)
                .OnDelete(DeleteBehavior.Restrict);

            // CarritoInternoItem -> CarritoInterno (cascade delete)
            modelBuilder.Entity<CarritoInternoItem>()
                .HasOne(i => i.CarritoInterno)
                .WithMany(c => c.Items)
                .HasForeignKey(i => i.CarritoInternoId)
                .OnDelete(DeleteBehavior.Cascade);

            // CarritoInternoItem -> Producto
            modelBuilder.Entity<CarritoInternoItem>()
                .HasOne(i => i.Producto)
                .WithMany()
                .HasForeignKey(i => i.IdProducto)
                .OnDelete(DeleteBehavior.Restrict);

            // Índices para CarritoInterno
            modelBuilder.Entity<CarritoInterno>()
                .HasIndex(c => c.IdNegocio);

            modelBuilder.Entity<CarritoInterno>()
                .HasIndex(c => c.IdUsuario);

            modelBuilder.Entity<CarritoInterno>()
                .HasIndex(c => c.Estado);

            // Índice para CarritoInternoItem
            modelBuilder.Entity<CarritoInternoItem>()
                .HasIndex(i => i.CarritoInternoId);

            // --- REFRESH TOKEN ---
            // RefreshToken -> Usuario (FK sin navegación)
            modelBuilder.Entity<RefreshToken>()
                .HasOne<Usuario>()
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);

            // Índice en UserId para búsquedas rápidas
            modelBuilder.Entity<RefreshToken>()
                .HasIndex(r => r.UserId);

            // Índice en Token para búsquedas únicas
            modelBuilder.Entity<RefreshToken>()
                .HasIndex(r => r.Token)
                .IsUnique();

            // Índice compuesto para búsquedas de tokens activos por usuario
            modelBuilder.Entity<RefreshToken>()
                .HasIndex(r => new { r.UserId, r.RevokedAt });
        }
    }
}