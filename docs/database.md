# Modelo de datos

SQLite en `habit.db`, dentro de `HABIT_DATA_DIR` (en Docker, el volumen `/app/data`). Las migraciones viven en `habit-api/Migrations`. Esta versión documenta lo que existe hoy; cada bloque del plan agrega sus tablas junto con su migración.

Toda tabla de datos personales lleva `UserId`. `HabitDb` aplica un filtro global por la persona autenticada en la petición.

`AiPreferences` guarda el proveedor por cuenta y cifra la clave con Data Protection. `MemoryQuizzes` conserva el último repaso de cada persona. `Questions` queda vacío si la persona lo omitió ese día. Al desactivar el repaso se borran ambas filas.

El usuario inicial (`Id = 1`) conserva sus datos y pasa a llamarse `admin` si todavía carece de contraseña. El primer ingreso emite una cookie de configuración limitada. La sesión normal se crea al guardar la contraseña. Las cuentas ya configuradas conservan su nombre y su contraseña. Las tablas de acceso se consultan antes de identificar a la persona. Las claves de Data Protection viven en `keys/` dentro de `HABIT_DATA_DIR` y se usan para leer el secreto TOTP y validar la cookie de configuración.

La planta no tiene tabla propia: sale de recorrer `DayRecords` en orden (`PlantEngine.Fold`), y cada vida y su marca de resiliencia se derivan de ese historial. Los días se cierran al consultar la planta y quedan guardados, así archivar un libro después no borra una falta.

`ReadingStoppedAt` se fija una vez al terminar de leer. El volcado libre guarda en `ActivityEvents.Reward` la recompensa calculada con el tiempo del servidor. Al cerrar el día se guarda en `DayRecords.Reward` la mayor recompensa alcanzada. El historial aplica el crecimiento doble, el tope de tres abonos y su uso automático ante una falta.

`MetadataStatus` es `Complete` cuando el libro tiene el total de páginas. Las portadas no están en la base: viven como archivos en `covers/<id>` dentro de `HABIT_DATA_DIR`.

```mermaid
erDiagram
    Users ||--o{ Books : "guarda"
    Users ||--o{ ReadingSessions : "lee"
    Books ||--o{ ReadingSessions : "se lee en"
    ReadingSessions ||--o{ ReviewAttempts : "se repasa en"
    Users ||--o{ ReviewAttempts : "responde"
    Users ||--o{ ActivityEvents : "registra"
    Users ||--o| AiPreferences : "configura"
    Users ||--o| MemoryQuizzes : "responde"

    AiPreferences {
        INTEGER UserId PK,FK
        TEXT Provider "id del proveedor"
        TEXT Model "id del modelo"
        TEXT BaseUrl "URL base opcional"
        TEXT ProtectedKey "clave cifrada opcional"
        INTEGER UseTimer "límite por pregunta, activo por defecto"
    }

    MemoryQuizzes {
        INTEGER UserId PK,FK
        TEXT Day "día local"
        TEXT Questions "preguntas y respuestas en JSON"
        INTEGER Answered "respuestas registradas"
        INTEGER Correct "respuestas correctas"
        INTEGER DeadlineUtcMs "vencimiento en milisegundos Unix de la pregunta abierta"
    }

    ReadingSessions {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        INTEGER BookId FK "NOT NULL"
        TEXT StartedAt "NOT NULL, UTC"
        INTEGER Minutes "15, 30 o vacío si fue libre; 10 legado"
        TEXT ReadingStoppedAt "UTC; fin de lectura, si fue registrado"
        TEXT EndedAt "UTC; vacío mientras está abierta"
        INTEGER PageTo
        TEXT Recall "volcado, máx. 5000"
        TEXT ClosedOn "día local en que terminó"
        INTEGER Stage "NOT NULL, 0 a 4"
        TEXT DueOn "día local del próximo repaso; vacío si no hay"
    }

    ReviewAttempts {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        INTEGER SessionId FK "NOT NULL"
        TEXT Day "NOT NULL, día local"
        INTEGER Remembered "NOT NULL"
    }

    Users ||--o{ DayRecords : "cierra"
    Users ||--o{ PauseRanges : "pausa"

    DayRecords {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT Day UK "NOT NULL, día local, único por usuario"
        TEXT Status "NOT NULL, Fulfilled, Missed o Neutral"
        INTEGER Reward "NOT NULL, mayor recompensa del día"
    }

    PauseRanges {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT From "NOT NULL, día local inclusive"
        TEXT To "NOT NULL, día local inclusive"
    }

    ActivityEvents {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT Kind "NOT NULL, SessionStarted, Volcado o Review"
        TEXT OccurredAt "NOT NULL, UTC"
        TEXT LocalDay "NOT NULL"
        INTEGER LocalMinute "NOT NULL, minutos desde medianoche"
        INTEGER Reward "NOT NULL, 0 ninguna, 1 doble, 2 doble y abono"
    }

    Users {
        INTEGER Id PK "NOT NULL"
        TEXT Username UK "NOT NULL, máx. 64"
        INTEGER IsAdmin "NOT NULL"
        TEXT TimeZone "NOT NULL, id IANA, máx. 64"
        TEXT PasswordHash "PBKDF2; vacío con el acceso apagado"
        TEXT TotpSecret "cifrado con Data Protection"
        INTEGER TotpEnabled "NOT NULL"
        INTEGER LastTotpStep "NOT NULL, evita reusar un código"
        INTEGER FailedLogins "NOT NULL"
        TEXT LockedUntil "UTC"
        INTEGER ReminderMinute "hora del aviso en minutos desde la medianoche; vacío: sin avisos"
        INTEGER ReminderRepeats "cantidad de repeticiones, 0 a 2"
        INTEGER ReminderInterval "minutos entre avisos"
        TEXT LastReminderDay "día local del último aviso"
        INTEGER LastReminderMinute "minuto local del último aviso"
        INTEGER LastReminderCount "envíos del último día con aviso"
    }

    Users ||--o{ PushDevices : "recibe avisos en"

    PushDevices {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT Endpoint UK "NOT NULL, servicio de push conocido por HTTPS"
        TEXT P256dh "NOT NULL"
        TEXT Auth "NOT NULL"
    }

    Users ||--o{ LoginSessions : "ingresa"
    Users ||--o{ RecoveryCodes : "respalda"

    AppSettings {
        INTEGER Id PK "NOT NULL"
        INTEGER AuthEnabled "Campo legado"
        TEXT VapidPublicKey "se crea al primer uso"
        TEXT VapidPrivateKey "cifrada con Data Protection"
        INTEGER BackupMinuteUtc "minuto UTC de la copia automática; vacío: desactivada"
        INTEGER BackupEveryDays "frecuencia diaria (1) o semanal (7)"
    }

    LoginSessions {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT TokenHash UK "NOT NULL, SHA-256 del token de la cookie"
        TEXT ExpiresAt "NOT NULL, UTC"
    }

    RecoveryCodes {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT Hash "NOT NULL, SHA-256, único por usuario"
        INTEGER Used "NOT NULL"
    }

    Books {
        INTEGER Id PK "NOT NULL"
        INTEGER UserId FK "NOT NULL"
        TEXT Title "NOT NULL, máx. 200"
        TEXT Author "NOT NULL, máx. 150"
        TEXT Isbn UK "ISBN-13, único por usuario"
        INTEGER TotalPages
        INTEGER Page
        TEXT Language "máx. 3"
        INTEGER PublicationYear
        TEXT Summary "máx. 1000"
        TEXT CoverType "tipo MIME de la portada en disco"
        INTEGER MetadataAttempts "NOT NULL, tope 5"
        INTEGER Archived "NOT NULL"
        TEXT MetadataStatus "NOT NULL, Complete o Pending"
        TEXT CreatedAt "NOT NULL, UTC"
    }
```
