# DATA MODEL — الجداول والعلاقات والـ migrations

**المشروع:** `clinic-whatsapp-bot` · **الإصدار:** 1.0 · **التاريخ:** ٢٠ ديسمبر ٢٠٢٦
**قاعدة البيانات:** PostgreSQL 16 · **ORM:** EF Core 8 (Npgsql)

قواعد عامة: كل المفاتيح `uuid` (توليد في الكود بـ `Guid.CreateVersion7()` مش في الداتابيز)، كل الأوقات `timestamptz` بـ UTC، كل النصوص `text`، وكل جدول فيه `created_at`. الجداول snake_case، والأعمدة snake_case.

---

## ١. العلاقات

```
clinics 1───n services
clinics 1───n working_hours
clinics 1───n patients
clinics 1───n appointments

patients 1───n conversations
conversations 1───n messages
conversations 1───n conversation_events
conversations 1───n appointments

services 1───n appointments
appointments 1───1 reminder_outbox
```

`webhook_events` مستقل (سجل خام للـ idempotency).

---

## ٢. الجداول

### 2.1 `clinics`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `slug` | text | unique, not null | `smileline-dubai` |
| `name_ar` | text | not null | عيادة سمايل لاين لطب الأسنان |
| `name_en` | text | not null | SmileLine Dental Clinic |
| `timezone` | text | not null | `Asia/Dubai` |
| `currency` | char(3) | not null | `AED` |
| `phone_display` | text | not null | رقم العيادة اللي بيتقال للمريض في حالة الطوارئ |
| `address_ar` | text | not null | |
| `address_en` | text | not null | |
| `slot_minutes` | int | not null, default 30 | وحدة الشبكة الزمنية |
| `booking_horizon_days` | int | not null, default 7 | أقصى مدى للعرض |
| `min_lead_minutes` | int | not null, default 120 | أقرب ميعاد = now + القيمة دي |
| `reminder_offset_minutes` | int | not null, default 1440 | بيقرأ منه الـ worker (override للإعداد العام) |
| `is_demo` | bool | not null, default true | بيظهر في اللوحة كتحذير "بيانات تجريبية" |
| `created_at` | timestamptz | not null | |

### 2.2 `working_hours`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `clinic_id` | uuid | FK → clinics, not null | |
| `day_of_week` | smallint | not null, check 0..6 | زي .NET `DayOfWeek`: 0=الأحد … 5=الجمعة، 6=السبت |
| `is_closed` | bool | not null, default false | |
| `opens_at` | time | null | مطلوب لو `is_closed = false` |
| `closes_at` | time | null | مطلوب لو `is_closed = false` |

**Unique:** `(clinic_id, day_of_week)`.
**Check:** `is_closed = true OR (opens_at IS NOT NULL AND closes_at IS NOT NULL AND closes_at > opens_at)`.

**Seed للديمو:** السبت–الخميس (`day_of_week` 6,0,1,2,3,4) من `09:00` لـ `18:00`. الجمعة (`5`) `is_closed = true`.

### 2.3 `services`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `clinic_id` | uuid | FK, not null | |
| `code` | text | not null | `checkup`, `cleaning`, `filling`, `whitening`, `root-canal`, `extraction`, `ortho-consult`, `implant-consult` |
| `name_ar` | text | not null | |
| `name_en` | text | not null | |
| `description_ar` | text | not null | ≤ ٧٢ حرف (حد واتساب للصف) |
| `description_en` | text | not null | ≤ ٧٢ حرف |
| `duration_minutes` | int | not null, check > 0 | مضاعف لـ `slot_minutes` |
| `price_amount` | numeric(10,2) | not null, check >= 0 | |
| `is_active` | bool | not null, default true | |
| `sort_order` | int | not null, default 0 | |
| `created_at` | timestamptz | not null | |

**Unique:** `(clinic_id, code)`.

**Seed (أسعار تجريبية بالدرهم — مش أسعار حقيقية):**

| code | name_ar | name_en | دقايق | AED |
|---|---|---|---|---|
| checkup | كشف وتشخيص | Checkup & diagnosis | 30 | 150 |
| cleaning | تنظيف الأسنان | Scaling & polishing | 30 | 250 |
| filling | حشوة تجميلية | Composite filling | 45 | 350 |
| whitening | تبييض الأسنان | Teeth whitening | 60 | 900 |
| root-canal | علاج عصب | Root canal treatment | 60 | 1200 |
| extraction | خلع ضرس | Tooth extraction | 45 | 400 |
| ortho-consult | استشارة تقويم | Orthodontic consultation | 30 | 200 |
| implant-consult | استشارة زراعة | Implant consultation | 30 | 250 |

### 2.4 `patients`

> **تعديل (٢١ ديسمبر ٢٠٢٦ — هوية المريض):** أرقام اختبار ميتا الجديدة بتبعت في الـ webhook هوية مستخدم (`user_id`/`username`) من غير رقم تليفون (`wa_id`). القرار: المريض يتحدد بـ **`user_id`**، و`wa_id` بقى **اختياري (nullable)**، و`username` **ليبل عرض بس** مش مفتاح.

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `clinic_id` | uuid | FK, not null | |
| `user_id` | text | not null | هوية المستخدم من الـ webhook (`contacts[0].user_id` / `messages[0].from_user_id`)، مثال `EG.1161603973157445` — ده المفتاح |
| `wa_id` | varchar(20) | null | رقم E.164 من غير + لو ميتا بعته، مثال `971501234567`؛ ممكن يكون فاضي في الصيغة الجديدة |
| `username` | text | null | `contacts[0].profile.username` — ليبل عرض بس، مش مفتاح |
| `profile_name` | text | null | `contacts[0].profile.name` من ميتا |
| `preferred_language` | char(2) | not null, default `ar` | `ar` \| `en` |
| `first_seen_at` | timestamptz | not null | |
| `last_seen_at` | timestamptz | not null | |

**Unique:** `(clinic_id, user_id)`. **Index:** `user_id`، و`wa_id` (جزئي: `WHERE wa_id IS NOT NULL`).

### 2.5 `conversations`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `clinic_id` | uuid | FK, not null | |
| `patient_id` | uuid | FK, not null | |
| `state` | text | not null, default `New` | شوف §٣ |
| `language` | char(2) | not null, default `ar` | |
| `status` | text | not null, default `bot` | `bot` \| `handoff` \| `closed` |
| `handoff_reason` | text | null | `patient_request` \| `emergency` \| `unknown_twice` \| `no_availability` \| `send_failure` \| `medical_question` |
| `handoff_at` | timestamptz | null | |
| `unknown_streak` | int | not null, default 0 | بيتصفر مع أي فهم ناجح |
| `pending_service_id` | uuid | FK → services, null | الخدمة المختارة قبل الحجز |
| `offered_slots` | jsonb | null | آخر ٣ مواعيد معروضة `[{start_utc, label_ar, label_en}]` |
| `slot_round` | int | not null, default 0 | عدد مرات "أوقات تانية" (حد أقصى ٣) |
| `last_inbound_at` | timestamptz | null | أساس حساب نافذة الـ٢٤ ساعة |
| `last_outbound_at` | timestamptz | null | |
| `created_at` | timestamptz | not null | |
| `updated_at` | timestamptz | not null | |

**Index (unique جزئي):** `(patient_id) WHERE status <> 'closed'` — محادثة مفتوحة واحدة بس لكل مريض.
**Index:** `(clinic_id, status, updated_at DESC)` — لليستة في اللوحة.

`offered_slots` مخزّن في الداتابيز مش في الذاكرة، عشان لو السيرفر قام في نص المحادثة، المريض يدوس على ميعاد اتعرض قبل كده والبوت يعرفه.

### 2.6 `messages`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `conversation_id` | uuid | FK, not null | |
| `direction` | char(2) | not null | `in` \| `out` |
| `wa_message_id` | text | null | من ميتا؛ للرسايل الخارجة بيتسجل بعد الإرسال |
| `type` | text | not null | `text` \| `interactive` \| `button_reply` \| `list_reply` \| `image` \| `audio` \| `video` \| `document` \| `sticker` \| `location` \| `unsupported` \| `template` |
| `body` | text | null | النص الظاهر (للداخل: نص المريض؛ للخارج: النص المرسل) |
| `payload` | jsonb | null | الرد التفاعلي كامل، أو رسالة ميتا الخام |
| `delivery_status` | text | not null, default `queued` | `queued` \| `sent` \| `delivered` \| `read` \| `failed` |
| `error_code` | text | null | مثال `131047` |
| `sent_by` | text | not null, default `bot` | `bot` \| `agent` (رد يدوي من اللوحة) |
| `created_at` | timestamptz | not null | |

**Unique:** `(wa_message_id) WHERE wa_message_id IS NOT NULL`.
**Index:** `(conversation_id, created_at)`.

### 2.7 `appointments`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `clinic_id` | uuid | FK, not null | |
| `patient_id` | uuid | FK, not null | |
| `conversation_id` | uuid | FK, not null | |
| `service_id` | uuid | FK, not null | |
| `booking_number` | text | not null | `SL-1042` — فريد لكل عيادة |
| `starts_at` | timestamptz | not null | UTC |
| `ends_at` | timestamptz | not null | UTC = starts + duration |
| `status` | text | not null, default `booked` | `booked` \| `cancelled` \| `completed` \| `no_show` |
| `price_amount` | numeric(10,2) | not null | snapshot وقت الحجز (السعر ممكن يتغير بعدين) |
| `currency` | char(3) | not null | snapshot |
| `google_event_id` | text | null | |
| `calendar_sync` | text | not null, default `pending` | `pending` \| `synced` \| `failed` |
| `calendar_error` | text | null | |
| `reminder_sent_at` | timestamptz | null | |
| `created_at` | timestamptz | not null | |
| `updated_at` | timestamptz | not null | |

**Unique:** `(clinic_id, booking_number)`.
**Unique (منع التعارض):** `(clinic_id, starts_at) WHERE status = 'booked'`.
**Index:** `(clinic_id, starts_at)` للاستعلام عن الحجوزات القادمة.

**قرار مقصود:** السعر بيتحفظ snapshot في الحجز، عشان لو الأسعار اتغيرت بعدين، الفاتورة واللوحة يعرضوا السعر اللي المريض اتقال له فعلًا.

### 2.8 `reminder_outbox`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `appointment_id` | uuid | FK, not null, unique | تذكير واحد لكل موعد |
| `due_at` | timestamptz | not null | |
| `attempts` | int | not null, default 0 | |
| `last_error` | text | null | |
| `processed_at` | timestamptz | null | |
| `created_at` | timestamptz | not null | |

**Index:** `(due_at) WHERE processed_at IS NULL`.

### 2.9 `webhook_events`

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `event_key` | text | not null, unique | `msg:{id}` أو `status:{id}:{status}` |
| `kind` | text | not null | `message` \| `status` \| `other` |
| `received_at` | timestamptz | not null | |
| `processed_at` | timestamptz | null | |
| `error` | text | null | |
| `raw` | jsonb | null | الحدث كامل للتصحيح |

**الاحتفاظ:** بيتمسح كل ٧ أيام (job بسيط أو `DELETE` في seed script). للديمو مش مهم.

### 2.10 `conversation_events` (التايم لاين)

| العمود | النوع | القيود | ملاحظات |
|---|---|---|---|
| `id` | uuid | PK | |
| `conversation_id` | uuid | FK, not null | |
| `type` | text | not null | `state_transition` \| `intent` \| `booking` \| `handoff` \| `calendar` \| `error` \| `agent_reply` |
| `from_state` | text | null | |
| `to_state` | text | null | |
| `detail` | jsonb | null | مثال: `{"service":"cleaning","slot":"2026-12-21T10:00:00+04:00"}` |
| `created_at` | timestamptz | not null | |

**Index:** `(conversation_id, created_at)`.

ده الجدول اللي اللوحة بتقرأ منه التايم لاين. مهم جدًا للفيديو: بيوضح للمشتري إن كل خطوة مسجلة.

---

## ٣. القيم المسموحة (Enums) — مصدر واحد للحقيقة

**`conversations.state`:** `New`, `AwaitingService`, `AwaitingBookIntent`, `AwaitingSlot`, `AwaitingConfirm`, `Booked`, `PostBooking`, `Handoff`, `Closed`.

**`conversations.status`:** `bot`, `handoff`, `closed`.

**`appointments.status`:** `booked`, `cancelled`, `completed`, `no_show`.

**`appointments.calendar_sync`:** `pending`, `synced`, `failed`.

**`messages.delivery_status`:** `queued`, `sent`, `delivered`, `read`, `failed`.

**قاعدة:** الـ enums في الكود C# بتتحول لـ `text` في الداتابيز (مش `int`)، عشان الداتابيز تتقرأ من غير كود، والتغيير المستقبلي ميكسرش ترتيب الأرقام.

---

## ٤. الـ Migrations

| الترتيب | الاسم | المحتوى |
|---|---|---|
| 1 | `InitialCreate` | كل الجداول (2.1 → 2.10) + كل الـ indexes + الـ checks |
| 2 | `AddConversationOfferedSlots` | **مثال** على migration إضافي لو احتاجت (متتعملش غير لو محتاجة فعلًا) |

**قواعد:**
- ممنوع تعديل migration بعد ما اتطبق. أي تغيير = migration جديد.
- ممنوع `EnsureCreated()`. `dotnet ef migrations add` → `dotnet ef database update`.
- كل configuration في `IEntityTypeConfiguration<T>` منفصل، مش attributes على الكيانات.

**مثال على القيود المهمة اللي لازم تتنفذ بالكود في `OnModelCreating`:**

```csharp
// منع حجز نفس الوقت مرتين — الحقيقة في الداتابيز مش في الكود
entity.HasIndex(a => new { a.ClinicId, a.StartsAt })
      .IsUnique()
      .HasFilter("status = 'booked'")
      .HasDatabaseName("ux_appointments_clinic_start_booked");
```

---

## ٥. الـ Seeder (بيانات الديمو)

`DemoSeeder` بيتشغل عند بدء التشغيل، **idempotent** (لو الـ slug موجود، ميعملش حاجة). ممنوع `HasData` لأنه مش بيقدر يحسب تواريخ نسبية.

بيعمل:
1. العيادة `smileline-dubai` (توقيت `Asia/Dubai`، عملة `AED`، `is_demo = true`).
2. ساعات العمل (السبت–الخميس ٩–٦، الجمعة إجازة).
3. الخدمات الثمانية بالأسعار اللي فوق.
4. **حجزين مستقبليين وهميين** (`SL-1001`, `SL-1002`) عشان صفحة الحجوزات متبقاش فاضية في الفيديو — بأسماء وهمية زي `Test Patient 1`، وأرقام تليفونات من أرقام اختبار ميتا بتاعته.
5. **مفيش محادثات وهمية.** المحادثة اللي في الفيديو لازم تكون حقيقية من واتساب، وإلا المشتري هيحس إنها mockup.

**سكربت `scripts/reset-demo.sh`:** بيمسح المحادثات والرسايل والحجوزات (مش الخدمات والعيادة) ويرجّع الداتابيز لحالة نضيفة قبل التصوير. لازم يشتغل قبل كل take.

---

## ٦. استعلامات أساسية (لللوحة والمواعيد)

**أقرب ٣ مواعيد متاحة لخدمة معينة** (منطق في `SlotService`، مش SQL خام):

1. هات `working_hours` للعيادة.
2. هات الحجوزات `booked` من `now + min_lead` لحد `now + horizon`.
3. لكل يوم: ولّد خانات بخطوة `slot_minutes` من `opens_at` لحد `closes_at − duration`.
4. استبعد أي خانة بتتقاطع مع حجز موجود (تقاطع = `start < bookedEnd AND end > bookedStart`).
5. استبعد اللي قبل `now + min_lead`.
6. رجّع أول ٣.

**المحادثات في اللوحة:**

```sql
SELECT c.id, c.state, c.status, c.language, c.updated_at,
       p.wa_id, p.profile_name,
       (SELECT body FROM messages m WHERE m.conversation_id = c.id ORDER BY m.created_at DESC LIMIT 1) AS last_message
FROM conversations c
JOIN patients p ON p.id = c.patient_id
WHERE c.clinic_id = @clinicId
ORDER BY c.updated_at DESC
LIMIT 50;
```

**الحجوزات القادمة:**

```sql
SELECT a.booking_number, a.starts_at, a.status, a.calendar_sync,
       s.name_ar, s.name_en, p.wa_id, p.profile_name
FROM appointments a
JOIN services s ON s.id = a.service_id
JOIN patients p ON p.id = a.patient_id
WHERE a.clinic_id = @clinicId AND a.starts_at >= @fromUtc AND a.starts_at < @toUtc
ORDER BY a.starts_at;
```

---

## ٧. الاحتفاظ والخصوصية

- رسايل ومحادثات: بتتحفظ للديمو كله، مفيش حذف تلقائي. في الإنتاج: سياسة احتفاظ بتتحدد مع العميل (سؤال مفتوح).
- `webhook_events.raw`: ٧ أيام.
- مفيش أي حقل بيخزن تفاصيل طبية (شكوى، تشخيص، صور أشعة). لو المريض كتب شكوى في رسالة، بتتحفظ كنص رسالة بس — ده الحد الأقصى.
- `DELETE /api/patients/{id}` **مش** في النطاق (حق الحذف في PDPL/GDPR بيتقال كسؤال مفتوح، مش بيتنفذ في الديمو).
