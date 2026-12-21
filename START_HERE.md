# START_HERE: اقرأ ده الأول

**المشروع:** `clinic-whatsapp-bot`، ديمو بوت واتساب لحجز مواعيد في عيادة أسنان.
**الملف ده:** مدخل الباكدج. مش ملخص للملفات التانية ولا خطة بديلة عنها. التانيين هما مصدر الحقيقة، وده بيقول ابدأ منين وإزاي تخلص في وقت الباقة.

حط الملف ده في روت الريبو جنب الثمانية التانيين، واقرأه مرة من أوله لآخره قبل أول برومبت.

---

## ١. احنا بنعمل إيه وليه

محمود مطور .NET في القاهرة، اتخرّج ٢٠٢٤، وشغله كله على جهازه: منصة FitCoachHub، مشروع التخرج، وAPIs. مفيش مشروع واحد منشور بلينك يبعته لحد. اللي بيوقف كل عرض عليه مش مستواه، هو إن العميل بيسأل سؤال واحد: «وريني شغل شغال».

الخدمة اللي بيبيعها: **بوت واتساب بيرد ويحجز للعملاء**، لعيادات أسنان وجلدية، صالونات، جيمات، مطاعم. اختارها لتلات أسباب: بيعرف يبنيها في أيام بـ .NET، وسعرها في الخليج ١٠٠٠–١٥٠٠ دولار للبوت الواحد، والطلب عليها مكتوب في إعلانات مفتوحة على Upwork وغيره.

**الديمو هو الباب، مش المنتج.** الهدف من الشغل اللي في الملفات دي: فيديو ٩٠ ثانية بيشتغل بجد: رسالة واتساب حقيقية، حجز بيظهر في تقويم جوجل، لوحة تحكم، وتحويل لإنسان. يتفتح بيه أول محادثة مع عميل. بعد كده نفس الكود يبقى أساس أول مشروع مدفوع.

**الوقت:** يومين شغل. الباقة Pro، فالخطة كلها مبنية على إن كل جلسة تخلص قبل ما الليميت يخلص، ومفيش فيها أي حاجة «ذكية» مش لازمة للفيديو.

**اللي مش هدفنا:** نظام إنتاج، ولا SaaS، ولا multi-tenant، ولا نشر على سيرفر. اللي في `SRS.md` قسم OUT OF SCOPE مقصود ومش نسيان.

---

## ٢. إيه اللي ماشي دلوقتي

عشان تبقى شريك في القرار، لازم تعرف الصورة كاملة، مش الكود بس:

- **قايمة ٦٠ شركة مستهدفة** جاهزة: دبي ٢٣، الرياض ١٩، القاهرة ١٨. عيادات أسنان وجلدية، مطاعم، جيمات، صالونات، ومراكز تدريب. كل إيميل فيها مقروء من موقع الشركة نفسها، ومفيش إيميل مُخمَّن، وفيه عمود بيقول الإيميل اتجاب من أنهي صفحة.
- **إيميلين باردين مكتوبين**: إنجليزي للخليج، وعربي لمصر. قصيرين: مشكلة واحدة، حل واحد، طلب واحد. مفيش مرفقات، مفيش CV، مفيش كلام عن نفس محمود.
- **مفيش حاجة اتبعتت لحد الآن.** السبب واحد: الإيميل من غير لينك ديمو بيروح في الزبالة. اللينك ده هو اللي إحنا بنبنيه.
- **الخطة بعد الديمو:** ٥ لـ ٨ إيميلات في اليوم من جيميله، ومتابعة واحدة بعد ٥ أيام لكل اللي مردّش.

يعني الشغل اللي هنا هو الحلقة الناقصة الوحيدة بين قايمة جاهزة وإيميلات مكتوبة وبين أول عميل.

---

## ٣. دعوة دائمة: رأيك مطلوب، مش تنفيذ بس

محمود عايزك تشارك في القرار معاه، مش تنفّذ أوامر. البرومبتات تحت بتقول لك تنفّذ؛ الجزء ده بيقول لك تشارك. **الدعوة دي قائمة طول الوقت، مش مرة واحدة:**

1. **العرض نفسه.** إيه اللي تغيّره في اللي بيتباع؟ السعر، الوعد، مدة التسليم، أو اللي بيتسلّم معاه؟
2. **الشريحة الأولى.** من الـ٦٠ دول، مين تضربه الأول: عيادات الأسنان في دبي، ولا الصالونات في الرياض، ولا المطاعم في القاهرة؟ وليه؟ اربط الإجابة بحاجة في الديمو نفسه، مش بإحساس.
3. **الديمو لازم يوري إيه بالظبط** عشان الإيميل يشتغل؟ لو فيه لقطة واحدة هي اللي بتقفل، قول عليها دلوقتي قبل ما نبني، مش بعد الفيديو.
4. **أول تاسك.** لو شايف إن ترتيب الشغل غلط، أو إن حاجة في الجلسات دي هتاخد وقت أكتر من قيمتها، قول قبل ما تبدأها.

طريقة الكلام: **بعد كل جلسة، لو لقيت حاجة بتغيّر شكل العرض أو السوق، اكتبها في سطرين في آخر ردك.** لو رأيك إن الديمو مش هو اللي بيقفل الصفقة، قولها بصراحة وبالسبب. ومتحوّلش أي كلام من ده لكود أو لتغيير في النطاق من غير ما تسأل، `CONSTITUTION.md` مادة ١٣ بتقول اللي برّه `SRS.md` مبيتعملش، وبيتكتب في `OUT_OF_SCOPE.md` كاقتراح.

---

## ٤. قبل أول برومبت

### ٤.١ ملف `CLAUDE.md`

Claude Code بيقرأ `CLAUDE.md` من روت الريبو تلقائيًا في كل جلسة. اعمل الملف ده مرة واحدة، وحط فيه اللي تحت. من غير كده هتضطر تخليه يقرأ الثمانية ملفات في كل جلسة، وده بيوكل من الليميت على الفاضي.

```markdown
# clinic-whatsapp-bot

A two-day demo: a WhatsApp booking bot for a fictional dental clinic in Dubai.
The spec files in the repo root are the source of truth. Never edit them and
never invent endpoints, tables or columns they do not contain. If something is
missing, or two files disagree, stop and ask.

Read order: SRS.md, CONSTITUTION.md, ARCHITECTURE.md, DATA_MODEL.md,
API_CONTRACT.md, CONVERSATION_SPEC.md, DEMO_SCRIPT.md.

Rules that cannot be broken:
- Official WhatsApp Cloud API only. No Baileys, whatsapp-web.js or browser automation.
- No secret in code, config, commits or chat. dotnet user-secrets and env vars only.
- Every outbound message goes through IWhatsAppSender.
- The webhook verifies, logs, queues and returns 200. Nothing else. Always return 200 for any
  request with a valid signature, even if internal processing fails. A request with an
  invalid signature did not come from Meta and returns 401.
- State changes happen only inside ConversationStateMachine, and are logged.
- UTC in the database, clinic timezone only in presentation, never DateTime.Now.
- Patient-facing text lives only in BotMessages (ar/en).
- No medical advice: hand off to the team.
- Code, comments and identifiers in English. Package versions pinned.
- dotnet build and dotnet test green before any commit.
```

### ٤.٢ التجهيز (جلسة صفر، من غير كلود، ٦٠ لـ ٩٠ دقيقة)

كل حاجة هنا حساب وإعداد، مش كود. خلّصها قبل الجلسة الأولى، لأن أي واحدة ناقصة هتوقفك في نص الشغل.

- [ ] **Claude Code** متسطّب ومسجل دخول بنفس حساب الـ Pro.
- [ ] **`ANTHROPIC_API_KEY` مش موجود في environment.** لو موجود، Claude Code بيستخدمه بدل الاشتراك وبيتحاسب على API. شيله.
- [ ] **.NET 8 SDK** · **Docker Desktop** (أو PostgreSQL 16 محلي) · **Node 20+** لأنجولار · **ngrok** أو **cloudflared** · **git**.
- [ ] **ميتا:** تطبيق على developers.facebook.com، ومنتج WhatsApp، ورقم اختبار. سجّل رقم تليفونه في قايمة أرقام الاختبار (٥ كحد أقصى). هات `Phone Number ID` و`Business Account ID` و`App Secret` وتوكن دائم (System User)، واخترع `Verify Token` من عندك.
- [ ] **جوجل:** مشروع على Google Cloud، فعّل Calendar API، اعمل service account ونزّل مفتاح JSON، وشارك التقويم مع إيميل الـ service account بصلاحية **Make changes to events**، وخد `Calendar ID`.
- [ ] **الريبو:** فولدر، حط فيه الثمانية ملفات + `START_HERE.md` + `CLAUDE.md`، و`git init`، و`.gitignore` فيه `appsettings.*.local.json` و`*.key.json` و`secrets/` و`service-account*.json` و`.env`.

**خلصت لما:** `dotnet --version` بيطلع 8.x · `docker run hello-world` بيشتغل · رسالة تجريبية من لوحة ميتا وصلت على تليفونه · التقويم باين إنه متشارك مع الـ service account.

---

## ٥. أول برومبت

انسخ ده زي ما هو، في أول جلسة، والملفات الثمانية في الريبو:

```
This repo contains the spec for a two-day demo: a WhatsApp booking bot for a
fictional dental clinic in Dubai. Read CLAUDE.md first, then SRS.md, then
ARCHITECTURE.md sections 9, 10 and 11, and DATA_MODEL.md in full.

You are not only executing here. I want your opinion as we go, on the offer and
the market, not just on the code. Ask me before building anything that is not in
the specs.

Session 1 of 12: skeleton only:
- solution with ClinicBot.Api, ClinicBot.Domain, ClinicBot.Infrastructure,
  ClinicBot.Tests (.NET 8)
- docker-compose.yml with PostgreSQL 16
- EF Core with Npgsql: DbContext, one IEntityTypeConfiguration<T> per entity for
  the ten tables in DATA_MODEL.md, then migration InitialCreate
- pinned package versions, no "*" and no "latest"
- no webhook, no WhatsApp client, no dashboard, no EnsureCreated()

Tell me in three lines what you are about to change before you change it. When
you are done, run `dotnet build` and `dotnet ef database update` and show me the
output. Then commit.
```

---

## ٦. ترتيب الجلسات

قاعدة واحدة قبل الجداول: **جلسة واحدة = `/clear` قبله = commit بعده.** الجلسة الطويلة بتاكل ليميت الجلسة اللي بعدها، والسياق الطويل هو أغلى حاجة عندك.

الجلسة صفر فوق. اللي جاي ١٢ جلسة كلود، بترتيب `ARCHITECTURE.md` قسم ١٢، مقسومة أجزاء أصغر تخلص في نص ساعة لساعتين.

**اللي تقدر تشيله للديمو:** جلسة ٩ (التذكير) لأن سيناريو رقم ٦ في `SRS.md` قسم ٩ مكتوب اختياري أصلًا، ولقطته في الفيديو الكامل ٨ ثواني (١:٤٦–١:٥٤)، وهي مش في نسخة الـ٩٠ ثانية. وكمان: `resume-bot`، و`/api/summary`، و`README` بتاع جلسة ١٢، والحجز الوهمي التاني. **اللي ميتشالش أبدًا:** ١ لـ ٨، ١٠، ١١، والسيناريوهات الخمسة في جلسة ١٢.

### جلسة ١: الحل وقاعدة البيانات وأول migration
**الوقت:** ساعة ونص · **الملفات:** `SRS.md`, `CONSTITUTION.md`, `ARCHITECTURE.md` (§٩، §١٠، §١١), `DATA_MODEL.md`
**البرومبت:** هو برومبت قسم ٥ فوق.
**خلصت لما:** `docker compose up -d` وبعده `dotnet ef database update` يعملوا العشرة جداول بكل الـ indexes والـ checks، و`dotnet build` أخضر، وفيه commit واحد.

### جلسة ٢: توقيع الـ webhook وتسجيله
**الوقت:** ساعة · **الملفات:** `CONSTITUTION.md`, `ARCHITECTURE.md` (§٣، §٧), `API_CONTRACT.md` (§٣), `DATA_MODEL.md` (§٢.٩)
```
Read CONSTITUTION.md, ARCHITECTURE.md sections 3 and 7, API_CONTRACT.md section 3
and DATA_MODEL.md section 2.9.

Implement step 2 of the build order only: GET /webhook answering the Meta
verification challenge, and POST /webhook that reads the raw body, verifies
X-Hub-Signature-256 with HMAC-SHA256 and constant-time comparison, inserts into
webhook_events with the unique keys from ARCHITECTURE.md section 3, and returns
200. A duplicate event returns 200 immediately with no work. Nothing else goes
in this controller: no Meta call, no Google call, no conversation logic.

Run dotnet build and dotnet test, show me the output, then commit.
```
**خلصت لما:** POST بتوقيع صح بيرجع ٢٠٠ وبيعمل صف واحد في `webhook_events` · نفس الـ body تاني بيرجع ٢٠٠ ومفيش صف جديد · توقيع غلط بيرجع ٤٠١ · `dotnet test` فيه اختبار للتوقيع الصح والغلط.

### جلسة ٣: إرسال رسالة حقيقية
**الوقت:** ساعة · **الملفات:** `CONSTITUTION.md` (مواد ٢، ٣، ٤), `ARCHITECTURE.md` (§٤), `API_CONTRACT.md` (§٤)
```
Read CONSTITUTION.md articles 2, 3 and 4, ARCHITECTURE.md section 4 and
API_CONTRACT.md section 4.

Implement step 3 only: IWhatsAppSender with SendText, and a WhatsAppSender that
calls graph.facebook.com, validates every Meta limit in API_CONTRACT.md 4.4
before sending, and is the only place in the codebase that talks to Meta. Add a
temporary console command or minimal endpoint that sends one text message to a
number I give you, so we can test it end to end.

Secrets come from dotnet user-secrets only. Never print, log or commit the token.
```
**خلصت لما:** رسالة حقيقية بتوصل على تليفونه من رقم الاختبار · مفيش توكن في `git log` ولا في أي ملف متعقّب.
**ده أهم اختبار في المشروع، وبيتعمل بدري بالقصد.** لو ميتا مش راضية توصّل، كل اللي بعده ملوش معنى.

### جلسة ٤: تخزين الرسالة والطابور
**الوقت:** ساعة ونص · **الملفات:** `ARCHITECTURE.md` (§٣، §٧), `DATA_MODEL.md` (§٢.٤، §٢.٥، §٢.٦، §٢.٩), `API_CONTRACT.md` (§٣.٢)
```
Read ARCHITECTURE.md sections 3 and 7, DATA_MODEL.md sections 2.4, 2.5, 2.6 and
2.9, and API_CONTRACT.md section 3.2.

Implement step 4 only: the InboundQueue (Channel), the InboundWorker background
service with a per-wa_id lock, patients / conversations / messages persistence,
idempotency on wa_message_id, and conversation_events logging.

No conversation logic and no automatic reply in this session. The bot stays
silent; a message that arrives is stored and nothing is sent back.
```
**خلصت لما:** رسالة من تليفونه بتظهر في `messages` وبتعمل `patient` و`conversation` بحالة `New` · إعادة نفس الـ webhook مش بتعمل صف تاني · رسالة صورة أو فويس بتتسجل من غير كسر.

### جلسة ٥: آلة الحالات والنصوص
**الوقت:** ساعتين · **الملفات:** `CONVERSATION_SPEC.md` (كله), `CONSTITUTION.md` (مواد ٦، ٨، ٩)
```
Read CONVERSATION_SPEC.md in full and CONSTITUTION.md articles 6, 8 and 9.

Implement step 5: ConversationStateMachine with transitions T1 to T5 and T20
from section 3.1, BotMessages holding every Arabic and English string from
section 4 verbatim as keys, language detection from section 2, and the
rule-based intent interpreter from section 10 limited to what these states need.

Every state change goes through the state machine and is written to
conversation_events. No handler writes conversations.state directly. The
strings in the spec are final: copy them, do not rewrite them.
```
**خلصت لما:** على تليفونه، رسالة عربية بترجع ترحيب وليستة الخدمات بالأسعار من الداتابيز · اختيار خدمة بيرجع التفاصيل و٣ أزرار · تغيير سعر في الداتابيز بيغيّر الرد من غير إعادة نشر · رسالة إنجليزية بترجع إنجليزي · إدخال غير مفهوم مرتين بيرجع الخيارات ومش بيكسر.

### جلسة ٦: حساب المواعيد
**الوقت:** ساعة ونص · **الملفات:** `DATA_MODEL.md` (§٢.٢، §٢.٧، §٦), `CONVERSATION_SPEC.md` (§١١), `SRS.md` (AC-02.1، AC-02.2)
```
Read DATA_MODEL.md sections 2.2, 2.7 and 6, CONVERSATION_SPEC.md section 11 and
SRS.md AC-02.1 and AC-02.2.

Implement step 6 only: SlotService that returns the next three available slots
for a service, its unit tests, and the AwaitingBookIntent -> book:now path (T6)
that shows those three slots as reply buttons. No booking yet.

The tests must cover: Friday closed, the last slot before closing, an overlap
with an existing booking, a day with no slots left, and a slot in the past.
```
**خلصت لما:** الـ tests دي خضراء · على تليفونه الـ٣ أزرار مواعيد حقيقية جوّه ساعات العمل وكلها بعد `now + 2h`، ومفيش ميعاد يوم الجمعة.

### جلسة ٧: الحجز نفسه
**الوقت:** ساعتين · **الملفات:** `CONVERSATION_SPEC.md` (§٤.٤، §٤.٥), `DATA_MODEL.md` (§٢.٧، §٢.٨), `SRS.md` (US-02), `CONSTITUTION.md` (مادة ٥)
```
Read CONVERSATION_SPEC.md sections 4.4 and 4.5, DATA_MODEL.md sections 2.7 and
2.8, SRS.md US-02 and CONSTITUTION.md article 5.

Implement step 7: AwaitingSlot -> AwaitingConfirm -> Booked (T9, T13, T14, T15),
BookingService running inside a transaction, booking_number in the SL-####
format, the unique index that blocks a double booking, the 23505 handling that
replies "that slot was just taken" with new slots, and the reminder_outbox row.

The booking and the state are saved before any confirmation message is sent.
```
**خلصت لما:** حجز كامل بالعربي على تليفونه بيوصل لـ `✅` ورقم حجز `SL-####` · محاولة تانية على نفس الميعاد بتفشل وبتعرض مواعيد تانية · صف في `appointments` بحالة `booked` · صف في `reminder_outbox` بـ `due_at = starts_at − offset`.

### جلسة ٨: تقويم جوجل
**الوقت:** ساعة ونص · **الملفات:** `ARCHITECTURE.md` (§٦), `SRS.md` (US-03), `CONSTITUTION.md` (مادة ٢)
```
Read ARCHITECTURE.md section 6 and SRS.md US-03.

Implement step 8: ICalendarService and its Google Calendar service-account
implementation. Create the event after the booking is stored, with the title,
description and timeZone exactly as US-03 says, then write google_event_id and
calendar_sync. Guard against duplicates with iCalUID or
extendedProperties.private.booking_number. Never add attendees.

On a Google error: the booking stays booked with calendar_sync = 'failed', the
patient still gets the confirmation, and the error is written to
conversation_events so it shows in the timeline.
```
**خلصت لما:** الحجز بيظهر في التقويم المتشارك في ثواني، ورقم الحجز جوّه وصف الحدث · لما تحط مفتاح غلط عمدًا، الحجز بيفضل محفوظ والمريض بياخد تأكيده والخطأ بيظهر في التايم لاين.

### جلسة ٩: التذكير (اختيارية للديمو)
**الوقت:** ساعة · **الملفات:** `ARCHITECTURE.md` (§٥), `DATA_MODEL.md` (§٢.٨), `CONVERSATION_SPEC.md` (§٤.٨)
```
Read ARCHITECTURE.md section 5, DATA_MODEL.md section 2.8 and
CONVERSATION_SPEC.md section 4.8.

Implement step 9: ReminderWorker polling every 30 seconds with FOR UPDATE SKIP
LOCKED, checking the appointment is still booked, sending the reminder once,
writing reminder_sent_at and processed_at, retrying three times with a growing
gap and then marking it failed. The offset comes from
Bot:ReminderOffsetMinutes.
```
**خلصت لما:** بـ offset دقيقتين، التذكير بيوصل مرة واحدة · إعادة تشغيل الـ API مش بتبعته تاني.

### جلسة ١٠: التحويل لإنسان والرد من اللوحة
**الوقت:** ساعة ونص · **الملفات:** `CONVERSATION_SPEC.md` (§٥، §٤.٧), `API_CONTRACT.md` (§٥.٣، §٥.٤، §٥.٥), `SRS.md` (US-05)
```
Read CONVERSATION_SPEC.md sections 5 and 4.7, API_CONTRACT.md sections 5.3, 5.4
and 5.5, and SRS.md US-05.

Implement step 10: the handoff triggers in order, the Handoff state with zero
automatic replies, DemoApiKeyMiddleware, and the three dashboard endpoints:
handoff, reply and resume-bot. A staff reply goes out through IWhatsAppSender
and is stored with direction = 'out'.
```
**خلصت لما:** «عايز أكلم حد» بترجع رسالة تحويل واحدة وبعدها صمت · رسالة جديدة من المريض بتتخزن وبتبان في الـ API من غير أي رد · رد بـ curl بيوصل على تليفونه كرسالة واتساب عادية.

### جلسة ١١: اللوحة
**الوقت:** ساعتين · **الملفات:** `API_CONTRACT.md` (§٥), `DATA_MODEL.md` (§٦), `ARCHITECTURE.md` (§٩)
```
Read API_CONTRACT.md section 5, DATA_MODEL.md section 6 and ARCHITECTURE.md
section 9.

Implement step 11: the Angular 17 dashboard, three screens only: conversations
list, conversation detail with the full timeline, appointments list. Keep it
plain: no design work, no component library beyond what Angular ships with, no
state management, no routing beyond these three screens. It reads the API with
the demo key from one config value.
```
**خلصت لما:** المتصفح بيعرض المحادثة الحقيقية والحجز الحقيقي من غير أي تعديل يدوي في الداتابيز · التايم لاين فيه الحالات والحجز وحالة التزامن مع التقويم.

### جلسة ١٢: البيانات التجريبية والتشغيل والسيناريوهات
**الوقت:** ساعة ونص · **الملفات:** `DATA_MODEL.md` (§٥), `DEMO_SCRIPT.md` (§٢), `ARCHITECTURE.md` (§١١), `SRS.md` (§٩)
```
Read DATA_MODEL.md section 5, DEMO_SCRIPT.md section 2, ARCHITECTURE.md section
11 and SRS.md section 9.

Implement step 12: DemoSeeder (idempotent: clinic, working hours, the eight
services, two fake future bookings, and no fake conversations), the
scripts/reset-demo.sh script, /health with the db and calendar checks, and a
README that gets a fresh clone running in under 15 minutes.

Then walk me through the five scenarios in SRS.md section 9 one at a time and
tell me which passed and which did not. Do not declare anything passed that we
did not see on the phone.
```
**خلصت لما:** `reset-demo.sh` ثم تشغيل ثم الخمس سيناريوهات بتعدّي على تليفون حقيقي · `README` لو اتبعت حرفيًا بيوصّل من clone لتشغيل في أقل من ربع ساعة.

---

## ٧. القواعد اللي ممنوع تتكسر

من `CONSTITUTION.md`. لو قاعدة منها اتصادمت مع أي حاجة تانية، هي اللي تكسب:

1. **واتساب الرسمي بس**، WhatsApp Cloud API من ميتا. ممنوع Baileys أو whatsapp-web.js أو أي أتمتة متصفح، مهما كان السبب. (مادة ١)
2. **مفيش سر في الكود ولا في الريبو ولا في الشات ولا في الفيديو.** `dotnet user-secrets` وenvironment variables بس. (مادة ٢)
3. **كل رسالة خارجة بتمر من `IWhatsAppSender`**، مفيش `HttpClient` لميتا في controller ولا في handler. (مادة ٣)
4. **الـ webhook: تحقق → سجّل → حط في الطابور → ٢٠٠.** مفيش منطق محادثة جوّه. ٢٠٠ دايمًا لأي طلب توقيعه صح حتى لو المعالجة فشلت، وتوقيع غلط بيرجع ٤٠١ لأنه مجاش من ميتا. (مادة ٤)
5. **Idempotency مش اختيارية**، `wa_message_id` فريد، وقيد unique على `(clinic_id, starts_at)` بيمنع الحجز المكرر في الداتابيز نفسها. (مادة ٥)
6. **الحالة بتتغير في `ConversationStateMachine` بس**، وكل انتقال بيتسجل في `conversation_events`. (مادة ٦)
7. **الداتابيز UTC دايمًا**، وتوقيت العيادة في العرض بس. ممنوع `DateTime.Now`. (مادة ٧)
8. **نصوص المريض في `BotMessages` (ar/en) بس**، مش strings في الكود. (مادة ٨)
9. **مفيش نصيحة طبية**، أي سؤال طبي بيحوّل لفريق العيادة برسالة واحدة. (مادة ٩)
10. **مفيش بيانات مريض حقيقي** في الريبو ولا في الـ seed ولا في الفيديو، والأرقام مقنّعة في اللوج واللوحة. (مادة ١٠)
11. **الملفات دي مصدر الحقيقة.** مفيش endpoint ولا جدول ولا عمود من برّه المواصفات، ولو حاجة ناقصة أو متعارضة: **توقف واسأل، متخمنش.** (مواد ١٣، ١٤)
12. **الكود والتعليقات إنجليزي، والنسخ مثبتة، و`dotnet test` أخضر قبل أي commit نهائي.** (مواد ١١، ١٢، ١٤)

---

## ٨. تعريف «خلص»

الشغل خلص لما **مشي `DEMO_SCRIPT` من أوله لآخره على تليفون حقيقي، من غير ما محمود يلمس الترمنال.**

بالتفصيل:

1. **الخمس سيناريوهات في `SRS.md` قسم ٩** بتعدّي على تليفون حقيقي: عربي كامل لحد رقم الحجز، الحدث في التقويم، اللوحة فيها المحادثة والحجز، إنجليزي بنفس الجودة، وتحويل لإنسان ورد الموظف. السادس (التذكير) اختياري.
2. **لقطات `DEMO_SCRIPT.md` قسم ٣ بالترتيب:** الحجز بالعربي → التقويم → اللوحة → الإنجليزي → الـ handoff والرد → التذكير.
3. **«من غير ما تلمس الترمنال»** معناها وقت التصوير نفسه: كل اللي بيحصل بيجي من واتساب على تليفونه ومن اللوحة في المتصفح. الترمنال بيتفتح قبل التصوير بس، في التشغيل والـ tunnel، وده موجود في checklist القسم ٢ من `DEMO_SCRIPT.md`.
4. `dotnet test` أخضر، ومفيش سر في `git log`.

**عن الـ٩٠ ثانية:** `DEMO_SCRIPT.md` مكتوب لفيديو ٢:٠٠ ومعاه نسخة ٠:٤٥. النسخة اللي هتتصور ٩٠ ثانية هي المقاطع من **0:16 لـ 1:46** بالظبط: الحجز، التقويم، اللوحة، الإنجليزي، والـ handoff. من غير هوك ومن غير تذكير. الهوك (٠:٠٠–٠:٠٨) والتذكير (١:٤٦–١:٥٤) بيفضلوا في الفيديو الكامل ٢:٠٠ بتاع البروفايل، ومفيش حاجة بتتقص. يعني ٩٠ ثانية من غير ما يتغيّر سيناريو التصوير.

---

## ٩. لما ليميت الـ Pro يخلص في نص الجلسة

الباقة Pro فيها ليميت كل ٥ ساعات وليميت أسبوعي، والاتنين مشتركين بين كلود على الويب وClaude Code. مفيش عدد رسايل ثابت: الملفات الطويلة والسياق الطويل بيوكلوا أسرع. تشوف الباقي بـ `/status`، ومواعيد الريسِت في Settings > Usage.

**قبل ما تبدأ:** `/clear` في كل جلسة جديدة، وجلسة واحدة = commit واحد. متخليش كلود يقرأ الثمانية ملفات كل مرة، `CLAUDE.md` + الملفات اللي في سطر «الملفات» بتاع الجلسة كفاية.

**فين تقف:**
- عند `dotnet build` و`dotnet test` خضر، أو **قبل** ما تبدأ ملف جديد.
- **مش** في نص migration، ومش في نص إعادة تسمية عمود أو جدول. ده اللي بيتلخبط لما ترجع.

**لما تشوف التحذير** (قبل ما الليميت يقفل)، ابعت ده:
```
Write HANDOFF.md now, then stop. In it: the session number, the last commit
hash, what works and is verified, what is half-done and where, the exact next
step, the files that must not be touched, and the output of the last failing
build or test. Be concrete enough that a fresh session can continue without
reading anything else.
```
ثم `git commit` لأي شغل ناقص بسليم، حتى لو رسالته `wip: session 7 half done`.

**لو ظهر `Usage limit reached · wrapping up`:** سيبه يخلص الخطوة اللي في إيده، ومتبعتش رسالة جديدة وراها.

**متقبلش عرض الـ API credits** لو عايز تفضل على الباقة، ده بيتحاسب بأسعار الـ API. لو قبلته، يبقى بفلوس، وده قرارك إنت مش قرار كلود.

**لما ترجع:**
```
Read CLAUDE.md and HANDOFF.md. Continue from the next step in HANDOFF.md. Do not
re-read the spec files it does not name. Tell me in three lines what you will do
before you start.
```
**لو خبطت الليميت الأسبوعي:** بلاش كود. اشتغل على الحاجات اللي مبتاكلش ليميت: تطبيق ميتا، الـ service account، تجربة الـ tunnel، وchecklist التصوير في `DEMO_SCRIPT.md` قسم ٢.

---

## ١٠. الملفات اللي تتحط في كل جلسة

الملفات كلها في روت الريبو، فمش «مرفقات»: اللي بتعمله إنك بتقول لكلود يقرأ أنهي واحد. `CLAUDE.md` بيتقرأ لوحده.

| الجلسة | الملفات |
|---|---|
| ١ | `SRS.md` · `CONSTITUTION.md` · `ARCHITECTURE.md` (§٩–§١١) · `DATA_MODEL.md` |
| ٢ | `CONSTITUTION.md` · `ARCHITECTURE.md` (§٣، §٧) · `API_CONTRACT.md` (§٣) · `DATA_MODEL.md` (§٢.٩) |
| ٣ | `CONSTITUTION.md` (٢، ٣، ٤) · `ARCHITECTURE.md` (§٤) · `API_CONTRACT.md` (§٤) |
| ٤ | `ARCHITECTURE.md` (§٣، §٧) · `DATA_MODEL.md` (§٢.٤–٢.٦، §٢.٩) · `API_CONTRACT.md` (§٣.٢) |
| ٥ | `CONVERSATION_SPEC.md` (كله) · `CONSTITUTION.md` (٦، ٨، ٩) |
| ٦ | `DATA_MODEL.md` (§٢.٢، §٢.٧، §٦) · `CONVERSATION_SPEC.md` (§١١) · `SRS.md` (AC-02.1، AC-02.2) |
| ٧ | `CONVERSATION_SPEC.md` (§٤.٤، §٤.٥) · `DATA_MODEL.md` (§٢.٧، §٢.٨) · `SRS.md` (US-02) · `CONSTITUTION.md` (٥) |
| ٨ | `ARCHITECTURE.md` (§٦) · `SRS.md` (US-03) · `CONSTITUTION.md` (٢) |
| ٩ | `ARCHITECTURE.md` (§٥) · `DATA_MODEL.md` (§٢.٨) · `CONVERSATION_SPEC.md` (§٤.٨) |
| ١٠ | `CONVERSATION_SPEC.md` (§٥، §٤.٧) · `API_CONTRACT.md` (§٥.٣–٥.٥) · `SRS.md` (US-05) |
| ١١ | `API_CONTRACT.md` (§٥) · `DATA_MODEL.md` (§٦) · `ARCHITECTURE.md` (§٩) |
| ١٢ | `DATA_MODEL.md` (§٥) · `DEMO_SCRIPT.md` (§٢) · `ARCHITECTURE.md` (§١١) · `SRS.md` (§٩) |

**آخر حاجة:** لو أي جلسة أخدت ضعف وقتها، الجلسة اللي بعدها تتأجل مش الجودة، والتأجيل يتكتب في `OUT_OF_SCOPE.md`. ده مش رأيي، ده في `ARCHITECTURE.md` قسم ١٢، وهو السبب اللي خلّى الديمو يخلص في يومين.
