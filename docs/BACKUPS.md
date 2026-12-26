# Backups de la base — RoKey MANAGEMENT

## Qué hace

El workflow `.github/workflows/db-backup.yml` (GitHub Actions) corre **todos los días a las 06:17 UTC**
(03:17 hora Argentina) sobre `main` y también se puede ejecutar a mano (`workflow_dispatch`):

1. Hace `pg_dump` del schema `public` de la base Supabase (todas las tablas de la aplicación), en
   formato custom comprimido.
2. Cifra el dump con AES-256-CBC + PBKDF2-SHA256 (600.000 iteraciones) usando la passphrase de
   `BACKUP_PASSPHRASE`. El repo es público, por eso el dump nunca se guarda ni se sube sin cifrar.
3. Sube el archivo cifrado como artifact `rokey-db-backup-AAAAMMDD` con retención de **30 días**.
   El almacenamiento de GitHub Actions queda **fuera de Supabase**.
4. En la misma corrida **descarga el artifact, lo descifra y lo restaura** en un Postgres 19
   efímero; verifica que existan las tablas principales y `"__EFMigrationsHistory"`. Si la
   restauración falla, el workflow queda en rojo (restore drill automático en cada copia).
   El dump, el restore y las verificaciones se ejecutan con la misma imagen oficial `postgres:19`
   (cliente y servidor coinciden de versión mayor), sin instalar clientes en el runner.

> Supabase **Free no incluye backups automáticos**: solo los planes Pro/Team/Enterprise tienen
> backups diarios (7/14/30 días). La documentación de Supabase recomienda a los proyectos Free
> exportar los datos y mantener copias off-site; eso es lo que automatiza este workflow.

## Configuración inicial (una sola vez)

1. **Generar la passphrase** (en Git Bash):

   ```bash
   openssl rand -base64 48
   ```

   Guardala en un gestor de contraseñas. Sin ella los artifacts son indescifrables. Si alguna vez
   se cambia `BACKUP_PASSPHRASE`, los backups viejos siguen necesitando la passphrase anterior.

2. **Obtener la URI de conexión**: Supabase Dashboard → proyecto → **Connect** → **Session pooler**
   → pestaña **URI**. Formato esperado:

   ```text
   postgresql://postgres.<project-ref>:<password>@aws-0-<region>.pooler.supabase.com:5432/postgres?sslmode=require
   ```

   - Tiene que ser el **Session pooler** (el backend usa ese modo) y en formato URI
     (`postgresql://...`), no el formato .NET `Host=...;Port=...`.
   - Si el password tiene caracteres especiales (`@`, `#`, `%`, etc.), reemplazalos por su versión
     URL-encoded.

3. **Cargar los secrets en GitHub**: repo `VictorNaitoon/RokeyManagement` →
   **Settings → Secrets and variables → Actions → New repository secret**:

   | Secret | Valor |
   | --- | --- |
   | `SUPABASE_DB_URL` | URI del paso 2 |
   | `BACKUP_PASSPHRASE` | passphrase del paso 1 |

4. **Mergear el PR a `main`**: los workflows programados corren solo desde la rama default.

5. **Primera corrida manual**: Actions → **Database Backup** → **Run workflow** (branch `main`).
   Verificar que el job termine en verde: hizo el dump, subió el artifact y pasó el restore drill.

## Restaurar un backup

Descargar el artifact desde la corrida: Actions → corrida → **Artifacts** →
`rokey-db-backup-AAAAMMDD`. Contiene un archivo `rokey-db-AAAAMMDD.dump.enc`.

### A) Restauración local con Docker (Git Bash)

```bash
# 1. Descifrar (Git Bash incluye openssl). Usar la passphrase de BACKUP_PASSPHRASE.
export BACKUP_PASSPHRASE='<passphrase>'
openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -md sha256 \
  -pass env:BACKUP_PASSPHRASE \
  -in rokey-db-AAAAMMDD.dump.enc -out rokey-db.dump

# 2. Levantar un Postgres 19 descartable en el puerto 55432
docker run -d --rm --name rokey-restore-db \
  -e POSTGRES_USER=restore -e POSTGRES_PASSWORD=restore -e POSTGRES_DB=rokey_restore \
  -p 55432:5432 postgres:19
for i in $(seq 1 30); do
  docker exec rokey-restore-db pg_isready -U restore -d rokey_restore >/dev/null 2>&1 && break
  sleep 1
done

# 3. Restaurar el dump en la base vacía
docker cp rokey-db.dump rokey-restore-db:/tmp/rokey-db.dump
docker exec rokey-restore-db pg_restore --clean --if-exists --exit-on-error \
  --no-owner --no-privileges -U restore -d rokey_restore /tmp/rokey-db.dump

# 4. Verificar
docker exec rokey-restore-db psql -U restore -d rokey_restore -c '\dt'
docker exec rokey-restore-db psql -U restore -d rokey_restore -c 'select count(*) from negocio;'

# 5. Limpiar
docker stop rokey-restore-db
rm -f rokey-db.dump
```

### B) Recuperación en un proyecto Supabase nuevo

1. Crear un proyecto Supabase nuevo (o una base vacía) y copiar su URI **Session pooler**.
2. Descargar y descifrar el dump como en A.
3. Restaurarlo con `pg_restore` de una versión igual o más nueva que el `pg_dump` que generó el
   backup (el workflow usa `postgres:19` para dump, restore y verificación):

   ```bash
   docker run --rm -v "$PWD:/work" -w /work postgres:19 \
     pg_restore --clean --if-exists --exit-on-error --no-owner --no-privileges \
     -d "<NUEVA_URI>" rokey-db.dump
   ```

4. En Render → servicio backend → **Environment**, actualizar `ConnectionStrings__WebApiDatabase`
   con la conexión del proyecto nuevo (Session pooler) y redeployar. La app al arrancar corre las
   migraciones (ya aplicadas en el dump: no hace nada) y el seed.
5. Verificar login y datos. Si el proyecto cambió, actualizar el secret `SUPABASE_DB_URL`.

## Limitaciones y notas

- **Retención**: los artifacts duran 30 días (máximo configurable 90 cambiando `retention-days` en
  el workflow). Si se necesita más historia o un segundo destino, descargar el artifact o agregar
  otro storage en el workflow.
- **Repo público**: el artifact está cifrado y la passphrase solo vive en GitHub Secrets; aun así,
  cualquier persona con acceso al repo puede descargar el archivo cifrado. Nunca subir un `.dump`
  sin cifrar ni pegar la passphrase en un commit, issue o log.
- **Alcance**: solo se respalda el schema `public` (todas las tablas de la aplicación). El stack no
  usa Auth ni Storage de Supabase.
- **GitHub** desactiva los workflows programados después de 60 días sin actividad en el repo;
  revisar la pestaña Actions o reactivarlo si quedó pausado.
- **Supabase Free** pausa el proyecto tras ~7 días sin actividad; si está pausado, el dump falla.
- Un fallo del workflow diario se ve en la pestaña Actions del repo (GitHub puede notificar por
  email según la configuración de notificaciones de la cuenta).
