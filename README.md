# Planta Minera Dorado S.A. - Sistema de Control de Inventario y Despacho

Sistema de escritorio empresarial desarrollado en **WPF (.NET 8)** y **Entity Framework Core** conectado a **SQL Server**, diseñado específicamente para la gestión operativa, control de herramientas, equipos mineros, equipos de protección personal (EPP), kárdex de almacén y dotación al personal de mina.

---

## 🏗️ Arquitectura del Sistema (N-Capas)

El proyecto está estructurado con una arquitectura limpia desacoplada en capas:
- **`InventarioMinero.Models`**: Entidades maestras de base de datos (17 tablas), DTOs y enumeraciones de negocio.
- **`InventarioMinero.DAL`**: Capa de acceso a datos con Entity Framework Core (`InventarioDbContext`), configuraciones Fluent API y sembrado de datos iniciales (`DbInitializer`).
- **`InventarioMinero.BLL`**: Capa de lógica de negocio y servicios especializados con inyección de dependencias por alcance (`Scoped`).
- **`InventarioMinero.WPF`**: Interfaz de usuario de alto impacto visual con tema oscuro industrial (`Dark Gold`), arquitectura MVVM (CommunityToolkit.Mvvm), validaciones y modales interactivos.

---

## 📦 Módulos Principales (Cobertura de las 17 Tablas del Sistema)

1. **Dashboard General**: Métricas clave en tiempo real, alertas de stock bajo y accesos directos de operación.
2. **Herramientas y Stock**: Catálogo de equipos y herramientas, control de existencias, stock mínimo/máximo y pañol de mina.
3. **EPP y Catálogo**: Elementos de protección personal clasificados por categoría (cascos, respiradores, botas, guantes, etc.).
4. **Requerimientos de Compra**: Generación manual y automatizada de hojas de pedido por stock mínimo con formato imprimible oficial.
5. **Movimientos y Kárdex**: Registro de ingresos y salidas con cálculo de saldos y trazabilidad total por herramienta o EPP.
6. **Préstamos de Herramientas**: Control de asignación y custodia temporal a personal minero con registro de devoluciones y estado físico del equipo.
7. **Dotación de EPP**: Entrega de equipamiento de seguridad a trabajadores con generación e impresión de Acta de Entrega oficial.
8. **Personal Minero y Cargos**: Directorio de operarios, supervisores, cargos de mina y áreas de labor.
9. **Usuarios y Accesos**: Control de cuentas del sistema, asignación de roles (Administrador, Supervisor, Almacenero) y seguridad con hashing **BCrypt**.

---

## ⚙️ Requisitos y Puesta en Marcha

1. **Base de Datos**:
   - Microsoft SQL Server (instancia local autodetectada: `.` o `.\SQLEXPRESS`).
   - Base de datos: `InventarioMineroDoradoSA`.
   - Se incluye el script completo en `database_init.sql` o se inicializa automáticamente al primer arranque mediante `DbInitializer`.

2. **Ejecución Directa**:
   - Doble clic en `INICIAR_SISTEMA_MINERO.bat` o el ejecutable compilado en la carpeta `Ejecutable/InventarioMinero.WPF.exe`.

3. **Credenciales por Defecto**:
   - **Administrador**: `admin` / `admin123`
   - **Almacenero**: `almacen` / `almacen123`

---

## 🌐 Acceso Web (Docker + Link HTTPS conectado a SQL Server local)

El sistema permite encender un servidor web en **Docker** con un enlace público seguro (**Cloudflare Tunnel**) conectado **en tiempo real a la misma base de datos SQL Server de la PC**. Todo registro realizado desde la web se guarda directamente en el SQL Server local y se refleja al instante en el ejecutable WPF.

### Desde el Ejecutable (Recomendado)
1. Abrir `INICIAR_SISTEMA_MINERO.bat` e iniciar sesión.
2. En la barra superior, pulsar **`Acceso Web (Docker)`**.
3. Pulsar **`▶ Encender Docker y Generar Link`** (la primera vez pedirá permiso de Administrador una sola vez para habilitar Autenticación Mixta, TCP/IP `1433`, regla de firewall y el usuario SQL `dorado_web`).
4. Copiar el enlace `https://...trycloudflare.com` con **`Copiar Link`** y compartirlo.
5. Cuando ya no necesites acceso externo, pulsar **`■ Apagar Acceso Web`**.

### Instalación en otra PC (Automática - Recomendada)
1. Copiar o clonar este repositorio (`git clone https://github.com/retamozorodrigo356-sys/PLANTA-DORADA.git`).
2. Hacer doble clic en **`INSTALADOR_COMPLETO_DORADO.exe`** *(con el ícono corporativo de Cia. Minera Plata Dorada S.A.; también disponible `INSTALADOR_COMPLETO_DORADO.bat` como alternativa)* y aceptar el permiso de Administrador una sola vez.
3. Pulsar **`▶ INSTALAR Y CONFIGURAR TODO`**. El instalador maestro:
   - Instala automáticamente lo que falte: **.NET 8 Desktop Runtime**, **SQL Server 2022 Express**, **SQL Server Management Studio (SSMS en Español)**, **WSL 2** y **Docker Desktop**.
   - Copia el sistema a `C:\PlantaMineraDorado` y crea acceso directo en el Escritorio y Menú Inicio.
   - Ejecuta `database_init.sql` (crea `InventarioMineroDoradoSA`, sus 17 tablas y usuarios `admin`/`almacen`), habilita Modo Mixto + TCP `1433` + usuario `dorado_web`, enlaza y valida automáticamente `appsettings.json`.
   - Precarga la imagen del sistema web y `cloudflared` dentro de Docker Desktop para que el botón **`Acceso Web (Docker)`** encienda en pocos segundos. *(Si Windows activa WSL 2 por primera vez, tras un reinicio único reanuda automáticamente la carga en Docker).*
   - **Opcional (USB / Semi-Offline):** también puedes colocar los instaladores `.exe` oficiales en la carpeta `Instaladores\` (ver `Instaladores\LEEME_INSTALADORES.txt`) y el instalador los usará sin volver a descargarlos.
   - **Desinstalar:** el mismo instalador incluye el botón **`Desinstalar Sistema`** (elimina archivos, accesos directos, contenedores/imagen Docker y regla de firewall, y te pregunta aparte si deseas conservar o borrar la base de datos `InventarioMineroDoradoSA`).

> **Nota manual:** si prefieres instalar los programas por separado, puedes ejecutar una sola vez **`CONFIGURAR_SQL_DOCKER.bat`** como Administrador e iniciar con **`INICIAR_SISTEMA_MINERO.bat`** *(también disponibles `INICIAR_DOCKER_LINK.bat` y `DETENER_DOCKER.bat`).*

---

## 🛠️ Tecnologías

- **.NET 8.0 Windows Desktop (WPF)**
- **Entity Framework Core 8.0 (SQL Server)**
- **CommunityToolkit.Mvvm 8.4**
- **Microsoft.Extensions.Hosting & DependencyInjection**
