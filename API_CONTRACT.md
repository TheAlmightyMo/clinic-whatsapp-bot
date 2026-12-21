# API CONTRACT

**المشروع:** `clinic-whatsapp-bot` · **الإصدار:** 1.0 · **التاريخ:** ٢٠ ديسمبر ٢٠٢٦
**Base URL محلي:** `http://localhost:5080` · **الردود:** `application/json; charset=utf-8`

---

## ١. قواعد عامة

| البند | القاعدة |
|---|---|
| الترميز | UTF-8. العربي في JSON عادي (مش `\uXXXX`)، والـ `Content-Type` فيه `charset=utf-8` |
| الأوقات | ISO 8601 UTC (`2026-12-21T06:00:00Z`). كل الردود UTC + حقل `display` بالتوقيت المحلي للعيادة |
| الترقيم | `page` (يبدأ من ١) و`pageSize` (افتراضي ٢٠، أقصى ١٠٠) |
| المصادقة (لوحة) | header: `X-Demo-Key: <Demo:ApiKey>`. غلط/مفقود → ٤٠١ |
| المصادقة (webhook) | `X-Hub-Signature-256` HMAC-SHA256. غلط/مفقود → ٤٠١ |
| شكل الخطأ | `application/problem+json` مع حقل `code` ثابت (شوف §٢) |
| الـ ids | uuid في المسار، صيغة خاطئة → ٤٠٠ |

---

## ٢. شكل الخطأ

```json
{
  "type": "https://httpstatuses.io/409",
  "title": "Slot no longer available",
  "status": 409,
  "code": "slot_unavailable",
  "detail": "The slot was booked by another patient.",
  "traceId": "00-8f1c...-01"
}
```

| `code` | HTTP | متى |
|---|---|---|
| `invalid_signature` | 401 | توقيع webhook غلط |
| `unauthorized` | 401 | `X-Demo-Key` غلط/مفقود |
| `validation_failed` | 400 | جسم/باراميتر ناقص أو غلط |
| `not_found` | 404 | محادثة/موعد مش موجود |
| `invalid_state` | 422 | العملية مش مسموحة في الحالة الحالية (مثال: رد يدوي على محادثة البوت فيها شغال) |
| `slot_unavailable` | 409 | الوقت اتحجز في نفس اللحظة |
| `no_availability` | 409 | مفيش مواعيد في المدى |
| `whatsapp_send_failed` | 502 | ميتا رفضت الإرسال (بيتضمن `metaCode`) |
| `calendar_sync_failed` | 502 | جوجل رفضت (بيتضمن `googleReason`) |
| `rate_limited` | 429 | حد معدل داخلي على الرد اليدوي (٦٠ رسالة/دقيقة) |

---

## ٣. Webhook (ميتا)

### 3.1 `GET /webhook` — التحقق

**Query:** `hub.mode`, `hub.verify_token`, `hub.challenge`

- `hub.mode == "subscribe"` و`hub.verify_token == WhatsApp:VerifyToken` → **200** بجسم = `hub.challenge` (نص خام، مش JSON).
- غير كده → **403** بجسم فاضي.

### 3.2 `POST /webhook` — استقبال

**Headers:** `X-Hub-Signature-256: sha256=<hex>` · `Content-Type: application/json`

**التحقق:**
```
expected = "sha256=" + hex(HMACSHA256(key = WhatsApp:AppSecret, data = rawRequestBody))
valid    = CryptographicOperations.FixedTimeEquals(utf8(expected), utf8(header))
```
- التوقيع على **البايتات الخام** قبل أي deserialization. لازم تفعيل `EnableBuffering` أو قراءة الجسم كـ `byte[]` مرة واحدة.
- فشل → **401** `invalid_signature`، ومفيش أي معالجة.
- نجاح → **200** `{"received": true}` في ≤ ٢ ثانية. المعالجة بعد كده في الخلفية.

**مثال جسم رسالة نص من مريض:**

```json
{
  "object": "whatsapp_business_account",
  "entry": [{
    "id": "102290129340398",
    "changes": [{
      "field": "messages",
      "value": {
        "messaging_product": "whatsapp",
        "metadata": { "display_phone_number": "971500000000", "phone_number_id": "1234567890" },
        "contacts": [{ "profile": { "name": "Ahmed" }, "wa_id": "971501234567" }],
        "messages": [{
          "from": "971501234567",
          "id": "wamid.HBgMOTcxNTAxMjM0NTY3FQIAEhgg...",
          "timestamp": "1766301600",
          "type": "text",
          "text": { "body": "السلام عليكم، عندكم تنظيف أسنان؟" }
        }]
      }
    }]
  }]
}
```

**مثال ضغط زرار:**

```json
{ "from": "971501234567", "id": "wamid.X1", "timestamp": "1766301660", "type": "interactive",
  "interactive": { "type": "button_reply", "button_reply": { "id": "svc:cleaning", "title": "تنظيف الأسنان" } } }
```

**مثال اختيار من ليستة:**

```json
{ "from": "971501234567", "id": "wamid.X2", "timestamp": "1766301660", "type": "interactive",
  "interactive": { "type": "list_reply", "list_reply": { "id": "svc:cleaning", "title": "تنظيف الأسنان", "description": "٣٠ دقيقة · ٢٥٠ درهم" } } }
```

**مثال تحديث حالة:**

```json
{ "messaging_product": "whatsapp", "statuses": [{
    "id": "wamid.HBgM...", "status": "delivered", "timestamp": "1766301605", "recipient_id": "971501234567" }] }
```

**اللي بيتجاهل بصمت (٢٠٠ برضه):** `object != "whatsapp_business_account"`، تغييرات مش `field = "messages"`، رسايل من غير `id`، رسايل من رقم البزنس نفسه.

---

## ٤. الرسائل الخارجة لميتا (عقد `IWhatsAppSender`)

**كل الإرسال:** `POST https://graph.facebook.com/{ApiVersion}/{PhoneNumberId}/messages`
**Header:** `Authorization: Bearer {AccessToken}` · `Content-Type: application/json`

### 4.1 نص

```json
{ "messaging_product": "whatsapp", "recipient_type": "individual",
  "to": "971501234567", "type": "text",
  "text": { "preview_url": false, "body": "تم تأكيد حجزك ✅" } }
```

### 4.2 أزرار (حد أقصى ٣)

```json
{ "messaging_product": "whatsapp", "to": "971501234567", "type": "interactive",
  "interactive": {
    "type": "button",
    "header": { "type": "text", "text": "تنظيف الأسنان" },
    "body": { "text": "المدة: ٣٠ دقيقة\nالسعر: ٢٥٠ درهم\nتحب تحجز؟" },
    "footer": { "text": "عيادة سمايل لاين" },
    "action": { "buttons": [
      { "type": "reply", "reply": { "id": "book:now",   "title": "احجز الآن" } },
      { "type": "reply", "reply": { "id": "book:other", "title": "خدمة تانية" } },
      { "type": "reply", "reply": { "id": "book:team",  "title": "كلّم الفريق" } }
    ]}
  } }
```

### 4.3 ليستة (حد أقصى ١٠ صفوف)

```json
{ "messaging_product": "whatsapp", "to": "971501234567", "type": "interactive",
  "interactive": {
    "type": "list",
    "header": { "type": "text", "text": "خدماتنا" },
    "body": { "text": "اختر الخدمة اللي تهمك:" },
    "footer": { "text": "عيادة سمايل لاين · دبي" },
    "action": {
      "button": "اختر الخدمة",
      "sections": [{ "title": "العلاجات", "rows": [
        { "id": "svc:checkup",  "title": "كشف وتشخيص",  "description": "٣٠ دقيقة · ١٥٠ درهم" },
        { "id": "svc:cleaning", "title": "تنظيف الأسنان", "description": "٣٠ دقيقة · ٢٥٠ درهم" }
      ]}]
    }
  } }
```

### 4.4 حدود لازم تتفحص قبل الإرسال (validation في الكود)

| الحقل | الحد |
|---|---|
| `text.body` | ٤٠٩٦ حرف |
| `interactive.body.text` | ١٠٢٤ حرف |
| `header.text` / `footer.text` | ٦٠ حرف |
| `button.title` | ٢٠ حرف |
| عدد الأزرار | ٣ |
| `action.button` (نص زرار الليستة) | ٢٠ حرف |
| صفوف الليستة | ١٠ |
| `row.title` | ٢٤ حرف |
| `row.description` | ٧٢ حرف |
| `sections` | ١٠ |

**الرد الناجح:** `200` وجسمه `{"messages":[{"id":"wamid...."}]}` → الـ `id` بيتخزن في `messages.wa_message_id`.

**أخطاء ميتا اللي لازم تتعرّف بالكود:** `131047` (برّا نافذة ٢٤ ساعة)، `131030` (رقم مش في قائمة الاختبار)، `190` (توكن غلط)، `4` (حد معدل)، `132000` (مشكلة في قالب/أزرار).

---

## ٥. لوحة التحكم (كلها `X-Demo-Key`)

### 5.1 `GET /api/conversations`

**Query:** `status` (اختياري: `bot|handoff`)، `page`، `pageSize`

```json
{
  "page": 1, "pageSize": 20, "total": 3,
  "items": [{
    "id": "0b7c...",
    "patient": { "waId": "971501234567", "maskedPhone": "+9715••••6789", "name": "Ahmed" },
    "state": "Booked", "status": "bot", "language": "ar",
    "lastMessage": { "direction": "out", "body": "تم تأكيد حجزك ✅", "at": "2026-12-20T17:05:00Z" },
    "updatedAt": "2026-12-20T17:05:00Z",
    "displayUpdatedAt": "٢٠ ديسمبر ٢٠٢٦، ٩:٠٥ م"
  }]
}
```

**ترتيب:** `updated_at DESC`.

### 5.2 `GET /api/conversations/{id}`

```json
{
  "id": "0b7c...",
  "patient": { "waId": "971501234567", "maskedPhone": "+9715••••6789", "name": "Ahmed", "preferredLanguage": "ar" },
  "state": "Booked", "status": "bot", "language": "ar",
  "handoffReason": null,
  "messages": [
    { "id": "m1", "direction": "in",  "type": "text", "body": "السلام عليكم", "deliveryStatus": "read", "at": "2026-12-20T17:00:00Z" },
    { "id": "m2", "direction": "out", "type": "interactive", "body": "اختر الخدمة", "deliveryStatus": "delivered", "sentBy": "bot", "at": "2026-12-20T17:00:01Z" }
  ],
  "appointments": [{ "id": "a1", "bookingNumber": "SL-1042", "startsAt": "2026-12-21T06:00:00Z", "displayStart": "السبت ٢١ ديسمبر، ١٠:٠٠ صباحاً", "status": "booked", "calendarSync": "synced" }],
  "timeline": [
    { "type": "state_transition", "from": "New", "to": "AwaitingService", "at": "2026-12-20T17:00:01Z" },
    { "type": "intent", "detail": { "intent": "BookService", "service": "cleaning" }, "at": "2026-12-20T17:00:20Z" },
    { "type": "booking", "detail": { "bookingNumber": "SL-1042" }, "at": "2026-12-20T17:01:10Z" },
    { "type": "calendar", "detail": { "status": "synced", "eventId": "abc123" }, "at": "2026-12-20T17:01:12Z" }
  ]
}
```

`messages` مرتبة تصاعدي. `timeline` مرتبة تصاعدي.

### 5.3 `POST /api/conversations/{id}/handoff`

**Body:** `{ "reason": "patient_request" }` (اختياري، افتراضي `patient_request`)

- محادثة `status = bot` → ٢٠٠:
```json
{ "id": "0b7c...", "status": "handoff", "state": "Handoff", "handoffAt": "2026-12-20T17:10:00Z" }
```
- `status = handoff` بالفعل → **200** (idempotent، من غير تغيير).
- `status = closed` → **422** `invalid_state`.

### 5.4 `POST /api/conversations/{id}/reply`

**Body:** `{ "text": "أهلاً، معك سارة من العيادة. إزاي أساعدك؟" }`

- مسموح بس لما `status = handoff`. غير كده → **422** `invalid_state` (الكود: البوت شغال، مفيش تدخل).
- النص: ١–١٠٠٠ حرف، مش فاضي بعد trim.
- النتيجة: رسالة بتتبعت لميتا، بتتخزن `direction = 'out'`, `sent_by = 'agent'`، وبيتسجل `conversation_events` نوع `agent_reply`.

```json
{ "messageId": "m9", "waMessageId": "wamid.Y1", "deliveryStatus": "sent", "at": "2026-12-20T17:11:00Z" }
```

- فشل ميتا → **502** `whatsapp_send_failed` مع `metaCode`، والرسالة بتتخزن `failed` (عشان تبان في اللوحة).

### 5.5 `POST /api/conversations/{id}/resume-bot`

- مسموح بس لما `status = handoff` → `status = bot`، والحالة تفضل زي ما هي (مثال `AwaitingService`)، والبوت يرد على الرسالة الجديدة بس.
- ٢٠٠: `{ "id": "0b7c...", "status": "bot", "state": "AwaitingService" }`
- غير مسموح → **422** `invalid_state`.

### 5.6 `GET /api/appointments`

**Query:** `from` (افتراضي: بداية اليوم بتوقيت العيادة)، `to` (افتراضي: +٧ أيام)

```json
{
  "items": [{
    "id": "a1", "bookingNumber": "SL-1042",
    "startsAt": "2026-12-21T06:00:00Z", "endsAt": "2026-12-21T06:30:00Z",
    "displayStart": "السبت ٢١ ديسمبر، ١٠:٠٠ صباحاً",
    "status": "booked", "calendarSync": "synced",
    "service": { "code": "cleaning", "nameAr": "تنظيف الأسنان", "nameEn": "Scaling & polishing" },
    "patient": { "waId": "971501234567", "maskedPhone": "+9715••••6789" },
    "reminderSentAt": null
  }]
}
```

### 5.7 `GET /api/services`

```json
{ "items": [{ "code": "cleaning", "nameAr": "تنظيف الأسنان", "nameEn": "Scaling & polishing",
  "durationMinutes": 30, "priceAmount": 250, "currency": "AED", "isActive": true }] }
```

### 5.8 `GET /health`

```json
{ "status": "ok", "db": true, "calendar": true, "queueDepth": 0, "version": "1.0.0" }
```
`status = "degraded"` لو `db` أو `calendar` = false. الكود ٢٠٠ في الحالتين (عشان مراقبة بسيطة متزعقش)، ما عدا `db = false` → **503**.

---

## ٦. `GET /api/summary` (اختياري — مفيد جدًا في الفيديو)

```json
{ "conversationsToday": 4, "bookingsToday": 2, "handoffs": 1, "avgFirstResponseMs": 1840 }
```

لو الوقت ضيّق، البند ده أول حاجة تتشال (مش في `SRS.md` كمتطلب لازم — بس رقم "متوسط زمن الرد" بيبيع).

---

## ٧. CORS

مسموح للوحة بس: `http://localhost:4200` (dev) و`http://localhost:5080` (لو الـ build اتخدم من `wwwroot`). ممنوع `AllowAnyOrigin`.

---

## ٨. أمثلة curl للاختبار السريع

```bash
# health
curl -s localhost:5080/health | jq

# محادثات
curl -s -H "X-Demo-Key: $DEMO_API_KEY" localhost:5080/api/conversations | jq '.items[0]'

# handoff
curl -s -X POST -H "X-Demo-Key: $DEMO_API_KEY" -H 'Content-Type: application/json' \
  -d '{"reason":"patient_request"}' localhost:5080/api/conversations/$ID/handoff | jq

# رد يدوي
curl -s -X POST -H "X-Demo-Key: $DEMO_API_KEY" -H 'Content-Type: application/json' \
  -d '{"text":"أهلاً، معك سارة. إزاي أساعدك؟"}' localhost:5080/api/conversations/$ID/reply | jq
```

**اختبار التوقيع محليًا (بدون ميتا):** سكربت `scripts/fake-webhook.sh` بياخد `wa_id` ونص، بيحسب التوقيع بـ `openssl` بالـ app secret، وبيبعت `POST /webhook`. ده اللي بيخليك تختبر الحالة كاملة من غير ما تمسك التليفون كل مرة.

---

## ٩. أسئلة مفتوحة في العقد

| # | السؤال |
|---|---|
| A1 | `WhatsApp:ApiVersion` النهائي (المحدد هنا `v21.0`) — يتأكد من مستندات ميتا يوم البناء |
| A2 | هل اللوحة محتاجة تعرض الرقم كامل ولا مقنّع دايمًا؟ (افتراضي: مقنّع + زرار "عرض") |
| A3 | هل الرد اليدوي مسموح برسالة واحدة لكل ضغطة، ولا محتاج دعم multi-line مع أزرار جاهزة؟ (افتراضي: نص حر، متعدد الأسطر مسموح) |
