# ARCHITECTURE — المعمارية وتدفق الرسالة

**المشروع:** `clinic-whatsapp-bot` · **الإصدار:** 1.0 · **التاريخ:** ٢٠ ديسمبر ٢٠٢٦

---

## ١. نظرة عامة

نظام واحد (monolith) بـ ٤ مكوّنات: API، طابور داخلي، worker، لوحة تحكم Angular. مفيش microservices، مفيش message broker خارجي، مفيش cache. السبب: الديمو لازم يشتغل بأمر واحد على لابتوب، وأي تعقيد إضافي بيوكل من اليومين.

```
                    ┌──────────────────────────┐
   المريض ──WhatsApp──▶│  Meta WhatsApp Cloud API │
                    └───────────┬──────────────┘
                        webhook │ (POST, موقّع)
                                ▼
┌───────────────────────────────────────────────────────────────┐
│  ClinicBot.Api  (.NET 8 Web API)                              │
│                                                               │
│  WebhookController ──▶ SignatureVerifier ──▶ webhook_events   │
│         │                                                     │
│         └──▶ InboundQueue (Channel<InboundEvent>)             │
│                        │                                      │
│                        ▼                                      │
│           InboundWorker (BackgroundService)                    │
│                 │  per-conversation lock                       │
│                 ├──▶ ConversationStateMachine  ──┐             │
│                 ├──▶ IIntentInterpreter          │             │
│                 ├──▶ SlotService                 │             │
│                 ├──▶ BookingService ─────────────┤             │
│                 │        ├──▶ ICalendarService ──┼──▶ Google   │
│                 │        └──▶ reminder_outbox    │   Calendar  │
│                 └──▶ IWhatsAppSender ◀───────────┘             │
│                            │                                   │
│  ReminderWorker (poll 30s) ─┘                                  │
│                                                               │
│  DashboardController (/api/*)  ◀── Angular 17 (localhost:4200) │
└───────────────────────────┬───────────────────────────────────┘
                            ▼
                    PostgreSQL 16 (Docker)
```

---

## ٢. المكوّنات ومسؤولياتها

| المكوّن | مسؤول عن | مش مسؤول عن |
|---|---|---|
| `WebhookController` | التحقق من التوقيع، التسجيل، الحط في الطابور، الرد ٢٠٠ | أي منطق محادثة |
| `InboundWorker` | سحب الحدث، قفل المحادثة، تشغيل الآلة، إرسال الرد | استقبال HTTP |
| `ConversationStateMachine` | تحديد الحالة الجديدة والرد المطلوب | إرسال فعلي، نداءات شبكة |
| `IIntentInterpreter` | تحويل نص حر لنية + درجة ثقة | تغيير الحالة |
| `SlotService` | حساب المواعيد المتاحة من ساعات العمل والحجوزات | إنشاء الحجز |
| `BookingService` | إنشاء الحجز بشكل ذري + رقم الحجز + جدولة التذكير | إرسال رسائل |
| `ICalendarService` | إنشاء event في Google Calendar | أي حالة محادثة |
| `IWhatsAppSender` | كل نداء خارجي لميتا (نص/تفاعلي/حالة) | صياغة النص |
| `ReminderWorker` | قراءة `reminder_outbox` المستحقة وإرسالها | حساب المواعيد |
| `BotMessages` | كل نصوص المريض ar/en | منطق |
| `DashboardController` | قراءة المحادثات والحجوزات، handoff، رد يدوي | منطق البوت |
| Angular | عرض وضغط أزرار | أي منطق أعمال |

**قاعدة الحدود:** الآلة بتقرر، الخدمات بتنفّذ، الـ controller بيوصّل. أي منطق أعمال في controller = مرفوض في المراجعة.

---

## ٣. تدفق الرسالة الداخلة (الترتيب إجباري)

1. ميتا بتبعت `POST /webhook` بجسم JSON وheader `X-Hub-Signature-256`.
2. `SignatureVerifier` بيحسب HMAC-SHA256 على الـ **raw body** بالـ `WHATSAPP_APP_SECRET` ويقارن بـ constant-time comparison. غلط → ٤٠١ + لوج، ومفيش أي معالجة.
3. `webhook_events` بيتسجل بمفتاح فريد:
   - رسالة: `msg:{wa_message_id}`
   - حالة: `status:{wa_message_id}:{status}`
   - مكرر → ٢٠٠ فورًا من غير أي شغل.
4. الرسالة بتتحول لـ `InboundMessage` (wa_id, نوع، نص أو payload الأزرار، wa_message_id، وقت) وبتتحط في `Channel<InboundMessage>`.
5. **الرد ٢٠٠** بيرجع هنا. مفيش أي نداء شبكة قبله.
6. `InboundWorker` بياخد الرسالة، وبياخد قفل على `wa_id` (per-conversation lock) عشان رسايل نفس المريض تتعالج بالترتيب وميتنافسوش على الحالة.
7. الـ worker:
   - يجيب/ينشئ `patient` و`conversation` (لو مفيش محادثة مفتوحة، ينشئ بحالة `New`).
   - يحدّد اللغة لو دي أول رسالة، ويحفظها.
   - يخزن الرسالة الداخلة في `messages` (idempotent على `wa_message_id`).
   - يحدّث `last_inbound_at`.
   - لو `status = 'handoff'`: يوقف هنا. مفيش رد تلقائي.
   - ينادي `ConversationStateMachine.Handle(...)` → بيرجع `(NewState, OutboundPlan)`.
   - ينفّذ الخطة (رسالة واحدة أو أكتر، أو حجز، أو handoff).
   - يسجل `conversation_events`، ويحدّث `conversations.state`.
8. كل رسالة خارجة: `IWhatsAppSender` → ميتا → `messages` بترجع `wa_message_id` من ميتا وتتخزن.
9. أي استثناء: يتسجل في `conversation_events` بنوع `error`، والرسالة تتعلّم `failed`. المريض مبياخدش رسالة خطأ تقنية — لو الرد فشل، بيتسجل ويتعمل retry مرة واحدة، وبعدها handoff صامت (بند Q في `CONVERSATION_SPEC.md`).

**ترتيب الحفظ قبل الإرسال:** الحالة والحجز بيتحفظوا **قبل** إرسال أي رسالة تأكيد. مفيش حالة "قولت للمريض إنه محجوز وأنا مش محجوز".

---

## ٤. تدفق الرسالة الخارجة

```
OutboundPlan → BotMessages[key][lang] → IWhatsAppSender.SendText/SendButtons/SendList
   → POST graph.facebook.com/{version}/{phone_number_id}/messages
   → 200 {messages:[{id}]} → messages.delivery_status='sent', wa_message_id=id
   → webhook statuses → delivered/read/failed
```

- **Retry:** مرة واحدة على `429` و`5xx` بفاصل ٢ ثانية، وبعدها `failed`.
- **حدود ميتا:** رسالة نص حر مسموحة خلال ٢٤ ساعة من آخر رسالة من المريض. في الديمو كل الردود جوّه النافذة. التذكير لو طلع برّا النافذة بيرجع خطأ `131047` — ده متوقع ومسجّل كسؤال مفتوح Q3.
- **الحدود التقنية اللي لازم تتحقق قبل الإرسال (validation في `IWhatsAppSender`):** نص ≤ ٤٠٩٦ حرف، جسم تفاعلي ≤ ١٠٢٤، header/footer ≤ ٦٠، عنوان زرار ≤ ٢٠، عدد الأزرار ≤ ٣، صفوف الليستة ≤ ١٠، عنوان صف ≤ ٢٤، وصف صف ≤ ٧٢. لو النص تعدّى حد، exception واضح وقت التطوير — مش رسالة مقطوعة للمريض.

---

## ٥. التذكيرات

- عند الحجز: صف في `reminder_outbox` بـ `due_at = starts_at − offset` (الإعداد `Bot:ReminderOffsetMinutes`، افتراضي 1440، وللديمو 2).
- `ReminderWorker` بيصحى كل ٣٠ ثانية، بياخد الصفوف اللي `due_at <= now` و`processed_at is null`، بترتيب `due_at`، بـ `FOR UPDATE SKIP LOCKED` (مهم لو فيه أكتر من instance مستقبلًا، ومجاني دلوقتي).
- قبل الإرسال: يتأكد إن الموعد لسه `booked`.
- بعد النجاح: `appointment.reminder_sent_at` + `reminder_outbox.processed_at`.
- بعد الفشل: `attempts++`، `last_error`، و`due_at += 5 min` لحد ٣ محاولات، وبعدها `processed_at` مع علامة فشل.

---

## ٦. Google Calendar

- المصادقة: **service account** بمفتاح JSON (مساره في الإعداد، المحتوى نفسه في secrets مش في الريبو).
- التقويم بيتشارك مع إيميل الـ service account بصلاحية **Make changes to events**.
- الإنشاء: `Events.Insert` على `calendarId` من الإعداد، `start/end` بـ `dateTime` + `timeZone: "Asia/Dubai"`.
- **ممنوع** إضافة `attendees`: service account مش بيقدر يضيف مدعوين من غير domain-wide delegation، والطلب هيرجع `403`. رقم المريض بيتكتب في الوصف.
- **الترتيب:** الحجز يتخزن أول (status=`booked`, `calendar_sync='pending'`) → نداء جوجل → تحديث `google_event_id` و`calendar_sync='synced'`. فشل جوجل = `calendar_sync='failed'` + حدث في التايم لاين، والمريض بياخد تأكيده. (شوف AC-03.3.)
- Idempotency: لو الـ worker أعاد المحاولة، بيتأكد إن `google_event_id` مش موجود قبل الإنشاء، وبيستخدم `booking_number` في حقل `iCalUID` أو `extendedProperties.private.booking_number` كمانع تكرار.

---

## ٧. التزامن والطابور

| السؤال | القرار | السبب |
|---|---|---|
| نوع الطابور | `System.Threading.Channels` (unbounded, single reader) | صفر اعتماديات، كفاية لديمو |
| ترتيب الرسائل | قفل لكل `wa_id` (`KeyedAsyncLock`) | رسايل نفس المريض بالترتيب |
| نسخة واحدة بس | أيوه، `replicas = 1` | الطابور في الذاكرة؛ الطابور الموزّع مش في النطاق |
| لو السيرفر وقع والطابور فيه رسايل | الرسايل بتضيع | مقبول للديمو، ومسجّل كقيد معروف. الحد: ميتا بتعيد إرسال الـ webhook لو مأخدناش ٢٠٠، فمعظم الحالات بتتعافى لوحدها |
| تعدد الحجوزات المتزامنة | قيد unique على الداتابيز + معالجة `23505` | الحقيقة في الداتابيز مش في الذاكرة |

---

## ٨. نقاط الفشل (الجدول اللي بيتسأل عليه في الانترفيو)

| # | الفشل | إزاي بيظهر | المعالجة | المريض بيشوف إيه |
|---|---|---|---|---|
| F1 | توقيع webhook غلط أو مفقود | ٤٠١ في اللوج | رفض، صفر معالجة | لا شيء (الرسالة مش من ميتا أصلًا) |
| F2 | ميتا بتعيد نفس الرسالة | نفس `wa_message_id` مرتين | تجاهل بصمت | رد واحد بس |
| F3 | توكن ميتا منتهي | `401` من Graph API | لوج error + تنبيه في `/health` | لا رد (بيتسجل failed) |
| F4 | حد معدل ميتا (`429`) | رد 429 | retry واحد بعد ٢ ثانية | رد متأخر ثانيتين |
| F5 | المريض برّا نافذة الـ٢٤ ساعة | خطأ `131047` | لوج + تعليم `failed` | مفيش رسالة (متوقع؛ template مطلوب — Q3) |
| F6 | Google Calendar بيرجع 403/500 | استثناء من `ICalendarService` | `calendar_sync='failed'`، الحجز محفوظ، حدث في التايم لاين | تأكيد عادي |
| F7 | الداتابيز واقعة وقت webhook | استثناء في التسجيل | الـ webhook بيرجع ٢٠٠ برضه + لوج | لا شيء الآن؛ ميتا هتعيد المحاولة |
| F8 | تعارض حجز (سباق) | `23505` على unique | الآلة بتعيد عرض مواعيد تانية | "الوقت ده اتحجز للتو، دي أقرب مواعيد تانية" |
| F9 | نص المريض مش مفهوم مرتين | عدّاد `unknown_streak = 2` | handoff | رسالة التحويل |
| F10 | صورة/فويس/ستيكر | نوع غير مدعوم | رد ثابت، مش بيتحسب unknown | "مش بقدر أسمع الرسائل الصوتية، اكتبلي بالكتابة" |
| F11 | السيرفر اتقفل قبل معالجة الطابور | رسالة في الذاكرة ضاعت | لا معالجة (قيد معروف) | المريض بيكتب تاني |
| F12 | رقم المريض مش مسجل في أرقام اختبار ميتا | خطأ `131030` | لوج واضح | مفيش رسالة |

---

## ٩. هيكل الحل

```
clinic-whatsapp-bot/
├─ src/
│  ├─ ClinicBot.Api/
│  │  ├─ Controllers/        WebhookController, ConversationsController, AppointmentsController, HealthController
│  │  ├─ Middleware/         DemoApiKeyMiddleware, ProblemDetailsExceptionMiddleware
│  │  ├─ Program.cs
│  │  └─ appsettings.json
│  ├─ ClinicBot.Domain/       Entities, Enums, ConversationStateMachine, BotMessages, IIntentInterpreter
│  ├─ ClinicBot.Infrastructure/
│  │  ├─ Persistence/        AppDbContext, Configurations/, Migrations/
│  │  ├─ WhatsApp/           WhatsAppSender, SignatureVerifier, Dtos
│  │  ├─ Google/             CalendarService
│  │  ├─ Booking/            SlotService, BookingService
│  │  ├─ Queue/              InboundQueue, InboundWorker, ReminderWorker, KeyedAsyncLock
│  │  └─ Seeding/            DemoSeeder
│  └─ ClinicBot.Tests/       StateMachineTests, SlotServiceTests, WebhookSignatureTests, IdempotencyTests
├─ dashboard/                Angular 17 standalone
├─ docker-compose.yml        postgres only
├─ README.md
└─ *.md (المواصفات دي)
```

**تبسيط مسموح:** لو الوقت ضيّق، `Domain` و`Infrastructure` يتدمجوا في `Api` بمجلدات، بشرط إن الواجهات (`IWhatsAppSender`, `ICalendarService`, `IIntentInterpreter`) تفضل interfaces. العقود في `API_CONTRACT.md` مش بتتغير.

---

## ١٠. الإعدادات (مفاتيح بس — القيم في secrets)

| المفتاح | مثال | إلزامي |
|---|---|---|
| `ConnectionStrings:Postgres` | `Host=localhost;Database=clinicbot;Username=postgres;Password=...` | ✅ |
| `WhatsApp:ApiVersion` | `v21.0` (شوف Q1) | ✅ |
| `WhatsApp:PhoneNumberId` | رقم من لوحة ميتا | ✅ |
| `WhatsApp:BusinessAccountId` | من لوحة ميتا | ✅ |
| `WhatsApp:AccessToken` | توكن دائم (System User) | ✅ |
| `WhatsApp:AppSecret` | لتحقق التوقيع | ✅ |
| `WhatsApp:VerifyToken` | نص من عندنا | ✅ |
| `Google:CalendarId` | إيميل التقويم | ✅ |
| `Google:ServiceAccountJson` | JSON كامل أو مسار ملف | ✅ |
| `Bot:ClinicSlug` | `smileline-dubai` | ✅ |
| `Bot:ReminderOffsetMinutes` | `1440` (ديمو: `2`) | ✅ |
| `Bot:Interpreter` | `rules` \| `claude` | ✅ |
| `Demo:ApiKey` | مفتاح اللوحة | ✅ |

`appsettings.json` فيه القيم غير السرية بس. أي مفتاح سرّي بيتحط `dotnet user-secrets set "..."`.

---

## ١١. التشغيل المحلي (اللي لازم ينجح قبل التصوير)

1. `docker compose up -d` → PostgreSQL 16 على 5432.
2. `dotnet user-secrets set` لكل المفاتيح السرية (سكربت `scripts/set-secrets.sh` بيقرا من `.env.local` اللي مش في الريبو).
3. `dotnet ef database update` → الجداول.
4. `dotnet run --project src/ClinicBot.Api` → API على `http://localhost:5080`.
5. `cloudflared tunnel --url http://localhost:5080` أو `ngrok http 5080` → رابط HTTPS عام.
6. في لوحة ميتا: Webhook URL = `{tunnel}/webhook`، Verify token = نفس القيمة، والاشتراك في حقل `messages`.
7. `cd dashboard && npm install && npm start` → لوحة على `localhost:4200`.
8. `curl {tunnel}/health` → `{"status":"ok","db":true,"calendar":true}`.

**قاعدة الديمو:** tunnel بيتفتح قبل التصوير بساعة، والرابط بيتسجل في مكان واحد. الروابط المجانية بتتغير كل تشغيل — لو اتغيرت، webhook في ميتا لازم يتحدث، وإلا كل الرسايل بتضيع.

---

## ١٢. ترتيب البناء (يومين)

**اليوم الأول**
1. حل + مشروع + Docker Postgres + EF Core + migration أولى (ساعتين).
2. `webhook_events` + تحقق التوقيع + رد ٢٠٠ + لوج (ساعة).
3. `IWhatsAppSender` + إرسال نص حقيقي لرقم المحمود (ساعة) — **ده أول اختبار حقيقي، بدري**.
4. `messages`, `patients`, `conversations` + تخزين الرسالة الداخلة (ساعة).
5. آلة الحالات: `New → AwaitingService → AwaitingBookIntent` بالنصوص (ساعتين).
6. `SlotService` + tests (ساعة ونص).

**اليوم التاني**
7. `AwaitingSlot → AwaitingConfirm → Booked` + `BookingService` + رقم الحجز (ساعتين).
8. Google Calendar + التحقق إن الـ event ظهر (ساعة).
9. التذكير (`reminder_outbox` + worker) (ساعة).
10. handoff + رد يدوي + `resume-bot` (ساعة).
11. لوحة Angular: محادثات + تفاصيل + حجوزات (ساعتين).
12. Seed + README + تشغيل الخمس سيناريوهات + تصوير (باقي اليوم).

لو أي بند أخد ضعف وقته، البند اللي بعده بيتأجل مش الجودة — والتأجيل بيتسجل.

---

## ١٣. المراقبة واللوجز

- لوج منظم (JSON) بمفاتيح: `wa_id` مقنّع، `conversation_id`، `state`، `event`، `duration_ms`.
- `/health` بيرجع: `db` (ping)، `calendar` (اختبار صلاحية خفيف مرة كل ٥ دقايق ومخزّن)، `queue_depth`.
- عدادات مفيدة للفيديو: عدد الرسايل الداخلة، عدد الحجوزات، عدد الـ handoffs، متوسط زمن الرد.

---

## ١٤. حدود التصميم (بتتقال بصراحة)

- **نسخة واحدة.** مفيش توزيع، مفيش HA، الطابور في الذاكرة.
- **عيادة واحدة.** مفيش multi-tenancy حقيقي، بس العمود `clinic_id` موجود من الأول عشان التوسع ميتطلبش إعادة كتابة.
- **مفيش template messages.** التذكيرات في الديمو جوّه الـ٢٤ ساعة.
- **اللوحة بلا مصادقة حقيقية.** مفتاح واحد في الهيدر.
- **مفيش تخزين لسجلات طبية.** البوت بيحجز، مش بيعالج. ده قرار مقصود بيقلل المخاطر القانونية.
