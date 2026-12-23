namespace ClinicBot.Domain.Messaging;

/// <summary>
/// Every patient-facing string, ar/en, keyed (CONSTITUTION art. 8; the text from
/// CONVERSATION_SPEC.md section 4). The strings here are the source of truth for
/// what the patient reads; placeholders in {braces} are filled by the state
/// machine. WhatsApp formatting uses single markers (*bold*), never Markdown.
/// </summary>
public static class BotMessages
{
    public readonly record struct Message(string Ar, string En)
    {
        public string For(string language) => language == "en" ? En : Ar;
    }

    private static readonly Dictionary<string, Message> Map = new(StringComparer.Ordinal)
    {
        // 4.1 greeting + services list
        ["greeting_body"] = new(
            "أهلاً وسهلاً في عيادة سمايل لاين لطب الأسنان 🦷\nاختر الخدمة اللي تهمك، أو اكتب سؤالك وأنا أساعدك.",
            "Welcome to SmileLine Dental Clinic 🦷\nPick a service, or just type your question."),
        // Mid-conversation services menu body — NEVER re-greets (the greeting is only
        // for the very first contact; see greeting_body).
        ["services_intro"] = new(
            "دي خدماتنا، اختر اللي يهمك 👇",
            "Here are our services — pick the one you need 👇"),
        ["services_header"] = new("خدماتنا", "Our services"),
        ["services_footer"] = new("عيادة سمايل لاين · دبي", "SmileLine Dental Clinic · Dubai"),
        ["services_button"] = new("اختر الخدمة", "Choose service"),
        ["service_row_description"] = new("{duration} دقيقة · {price} درهم", "{duration} min · AED {price}"),

        // 4.2 service details
        ["service_details_body"] = new(
            "*{name}*\nالمدة: {duration} دقيقة\nالسعر: {price} درهم\n{description}\nتحب تحجز؟",
            "*{name}*\nDuration: {duration} min\nPrice: AED {price}\n{description}\nWould you like to book?"),
        ["btn_book_now"] = new("احجز الآن", "Book now"),
        ["btn_book_other"] = new("خدمة تانية", "Other service"),
        ["btn_book_team"] = new("كلّم الفريق", "Talk to team"),

        // 4.3 slots offer
        ["slots_offer_body"] = new(
            "أقرب المواعيد المتاحة:\n١) {slot1_label}\n٢) {slot2_label}\n٣) {slot3_label}",
            "Next available appointments:\n1) {slot1_label}\n2) {slot2_label}\n3) {slot3_label}"),
        ["btn_more_times"] = new("أوقات تانية", "More times"),

        // The three buttons are the fastest path for a patient with no preference; this
        // line is for the one who knows their time. Only three buttons fit in a WhatsApp
        // message, so without it the shortlist READS like the whole of availability.
        ["slots_range_hint"] = new(
            "أو اكتبلي أي وقت يناسبك — عندنا مواعيد كل {slot} دقيقة من {open} لـ {close}.",
            "Or just tell me any time that suits you — we have appointments every {slot} minutes from {open} to {close}."),

        // 4.4 booking summary
        ["booking_summary_body"] = new(
            "تأكيد الحجز:\nالخدمة: {name}\nالوقت: {slot_label} ({duration} دقيقة)\nالمكان: {address}\nالسعر: {price} درهم — يُدفع في العيادة\nنأكد الحجز؟",
            "Booking summary:\nService: {name}\nTime: {slot_label} ({duration} min)\nLocation: {address}\nPrice: AED {price} — payable at the clinic\nConfirm this booking?"),
        ["btn_confirm"] = new("أكد الحجز", "Confirm"),
        ["btn_change_time"] = new("غيّر الوقت", "Change time"),
        ["btn_cancel"] = new("إلغاء", "Cancel"),

        // 4.5 booking confirmed
        ["booking_confirmed_body"] = new(
            "تم تأكيد حجزك ✅\nرقم الحجز: {booking_number}\n{slot_label}\n{name} · {duration} دقيقة\n{address}\n\nبنبعتلك تذكير قبل الموعد. لو محتاج تغيّر، اكتب: موعدي",
            "Your appointment is confirmed ✅\nBooking number: {booking_number}\n{slot_label}\n{name} · {duration} min\n{address}\n\nWe'll send you a reminder before your visit. To check your booking, type: my appointment"),

        // 4.6 post booking
        ["post_booking_body"] = new("تحب تعمل إيه كمان؟", "Anything else?"),
        ["btn_book_new"] = new("احجز تاني", "Book again"),
        ["btn_my_appointment"] = new("موعدي", "My appointment"),

        // 4.7 handoff
        ["handoff_notice"] = new(
            "وصلت رسالتك لفريق العيادة، وحد هيرد عليك في أقرب وقت خلال ساعات العمل (٩ صباحاً – ٦ مساءً، الجمعة إجازة).",
            "Your message is with the clinic team. Someone will reply during working hours (9 AM – 6 PM, closed Friday)."),
        ["emergency_notice"] = new(
            "لو الألم شديد أو فيه نزيف، من فضلك اتصل بالعيادة على {phone_display} أو رُوح أقرب مركز طوارئ.\nحوّلت رسالتك لفريق العيادة.",
            "If the pain is severe or there is bleeding, please call the clinic on {phone_display} or go to the nearest emergency department.\nI've passed your message to the clinic team."),

        // 4.8 reminder
        ["reminder_body"] = new(
            "تذكير بموعدك 🦷\n{name}\n{slot_label}\n{address}\nلو محتاج تغيّر الموعد، اكتب: موعدي",
            "Appointment reminder 🦷\n{name}\n{slot_label}\n{address}\nTo check your booking, type: my appointment"),

        // 4.9 admin info
        ["hours"] = new(
            "ساعات العمل: السبت – الخميس، ٩ صباحاً – ٦ مساءً. الجمعة إجازة.",
            "Working hours: Sat–Thu, 9 AM – 6 PM. Closed Friday."),
        ["location"] = new(
            "العنوان: {address}\nتقدر تفتح الموقع على الخريطة من هنا: {maps_link}",
            "Address: {address}\nMap: {maps_link}"),
        ["prices_header"] = new("أسعارنا:", "Our prices:"),
        ["prices_row"] = new("{name} — {price} درهم ({duration} دقيقة)", "{name} — AED {price} ({duration} min)"),
        ["my_appointment_found"] = new(
            "أقرب موعد ليك:\n{booking_number}\n{slot_label}\n{name}\nلو محتاج تغيّر، كلّم الفريق.",
            "Your next appointment:\n{booking_number}\n{slot_label}\n{name}\nTo change it, talk to the team."),
        ["my_appointment_none"] = new(
            "مفيش حجز مسجّل على الرقم ده. تحب تحجز؟",
            "No booking found on this number. Would you like to book?"),
        ["no_availability"] = new(
            "مفيش مواعيد متاحة في الأيام الجاية. حوّلت طلبك للفريق وهما هيكلموك بمواعيد تانية.",
            "No appointments available in the coming days. I've passed your request to the team."),
        ["slot_taken"] = new(
            "الوقت ده اتحجز للتو. دي أقرب مواعيد تانية:",
            "That time was just taken. Here are the next available ones:"),
        // Clinic-facing, not patient-facing: the two messages sent to the clinic's own
        // number so a booking or a handoff reaches a person instead of waiting in a
        // dashboard nobody has open. Kept here so every word the bot sends is in one file.
        // A new booking replaces the old one, so the old time stops being held. Said
        // plainly: a patient who is not told still believes the first appointment stands,
        // and turns up for whichever they remember.
        ["previous_released"] = new(
            "\nحجزك القديم {booking_number} ({slot}) اتلغى، والميعاد ده مابقاش محجوز ليك.",
            "\nYour previous booking {booking_number} ({slot}) is cancelled, so that time is no longer held for you."),

        ["clinic_new_booking"] = new(
            "حجز جديد 🦷\nرقم الحجز: {booking_number}\nالخدمة: {name}\nالوقت: {slot_label}\nالمريض: {patient}",
            "New booking 🦷\nBooking number: {booking_number}\nService: {name}\nTime: {slot_label}\nPatient: {patient}"),
        ["clinic_handoff"] = new(
            "محادثة محتاجة ردّ من الفريق 💬\nالسبب: {reason}\nالمريض: {patient}\nآخر رسالة: {last_message}",
            "A conversation needs the team 💬\nReason: {reason}\nPatient: {patient}\nLast message: {last_message}"),

        ["unsupported_media"] = new(
            "معلش، مش بقدر أفتح الصور والرسايل الصوتية. اكتبلي بالكتابة وأنا أساعدك.",
            "Sorry, I can't open images or voice notes. Please type your message."),
        ["unknown_first"] = new(
            "معلش، ما وصلنيش قصدك. تحب تحجز موعد، تعرف الأسعار، ولا تكلم حد من الفريق؟",
            "Sorry, I didn't get that. Do you want to book, see prices, or talk to the team?"),
        ["cancel_ack"] = new(
            "تمام، مفيش حجز. تحب نبدأ من الأول؟",
            "Okay, no booking made. Start again?"),
        // A CONFIRMED booking was cancelled — say which one, so "no booking" is never
        // claimed while the appointment is still live.
        ["booking_cancelled"] = new(
            "تم إلغاء حجزك {booking_number} ({slot}). تحب تحجز موعد تاني؟",
            "Your booking {booking_number} ({slot}) has been cancelled. Would you like to book another time?"),
        // The duplicate guard would have repeated the previous message; say something
        // else rather than leaving the turn silent.
        ["still_here"] = new(
            "تحت أمرك 🌟 تحب تحجز موعد، تعرف الأسعار، ولا تكلم الفريق؟",
            "I'm here 🌟 Would you like to book, see prices, or talk to the team?"),
        ["thanks_ack"] = new(
            "العفو 🌟 تحت أمرك في أي وقت.",
            "You're welcome 🌟 Anytime."),

        // --- conversational layer (LLM extractor) ---
        // Named opener, prepended to a booking step when we have a real patient name.
        ["name_prefix"] = new("يا {name}، ", "{name}, "),
        // The requested time is not available: say so and NAME the nearest real one,
        // never quietly substitute it ({slot} is filled with the nearest offer).
        ["time_unavailable"] = new(
            "الوقت اللي طلبته مش متاح. أقرب موعد متاح: {slot}. أو اختر من دول:",
            "The time you asked for isn't available. The nearest is {slot}. Or pick one of these:"),
        // Confidence gate: name what we understood and ask, instead of a menu.
        ["clarify_service"] = new(
            "فهمت إنك مهتم بـ {name}، صح؟",
            "Just to confirm — you're interested in {name}?"),
        ["btn_something_else"] = new("حاجة تانية", "Something else"),
        // Asked only when the webhook carried no phone and none is on file.
        ["ask_phone"] = new(
            "تمام. ممكن رقم تليفونك عشان نأكد الحجز؟",
            "Great. What's the best phone number to confirm your booking?"),
        // Confirm step, unrecognized input: one short line + the options — never a repeat
        // of the summary that was already sent.
        ["not_understood_confirm"] = new(
            "معلش، مش واضح. تحب تأكد الحجز، تغيّر الوقت، ولا تلغي؟",
            "Sorry, I didn't catch that. Confirm the booking, change the time, or cancel?"),
        // The draft did not change (e.g. the service was restated): ask for the action
        // without re-sending the summary the patient already has.
        ["confirm_still_pending"] = new(
            "لسه مستنيين تأكيدك. تحب تأكد الحجز، تغيّر الوقت، ولا تلغي؟",
            "Still waiting on your confirmation. Confirm, change the time, or cancel?"),
        // Book-intent step, unrecognized input: one short line + the same two options,
        // never a re-plan of the identical service card.
        ["book_intent_options"] = new(
            "معلش، مش واضح. تحب تحجز {name}، ولا تشوف خدمة تانية؟",
            "Sorry, I didn't catch that. Book {name}, or see another service?"),
        // The patient named another service after accepting a time. Switch, but say
        // plainly that the time belonged to the other service and must be re-chosen —
        // never drop it silently.
        ["service_switched"] = new(
            "تمام، غيّرنا لـ {name}. الوقت اللي اخترته كان للخدمة التانية، فمحتاجين نختار وقت جديد:",
            "Switched to {name}. The time you picked was for the other service, so we need to choose a new one:"),
        // Slot step, unrecognized input: guide without re-sending the identical list.
        ["pick_a_slot"] = new(
            "معلش، مش فاهم. اختر موعد من دول، أو اكتب «مواعيد تانية»:",
            "Sorry, I didn't catch that. Pick one of these, or type \"other times\":"),
        ["more_slots_handoff"] = new(
            "تحب حد من الفريق يساعدك في اختيار الوقت؟",
            "Would you like someone from the team to help you pick a time?"),
        ["btn_yes"] = new("أيوه", "Yes"),
        ["btn_no"] = new("لا", "No"),
        ["medical_redirect"] = new(
            "سؤالك طبي، والفريق هو اللي يقدر يساعدك فيه. حوّلت رسالتك لهم.",
            "That's a medical question — the clinic team can help. I've passed it to them."),

        // insurance (bot answers "do you take X" from the clinic's list)
        ["insurance_accepted"] = new(
            "أيوه، بنقبل تأمين {insurer} ✅ تحب تحجز موعد؟",
            "Yes, we accept {insurer} ✅ Would you like to book an appointment?"),
        ["insurance_list"] = new(
            "التأمينات اللي بنقبلها حاليًا:\n{insurers}\nلو تأمينك مش في القايمة، كلّمنا وهنشوفلك حل.",
            "The insurers we currently accept:\n{insurers}\nIf yours isn't listed, message us and we'll help."),
        ["insurance_not_accepted"] = new(
            "معلش، {insurer} مش ضمن التأمينات اللي بنقبلها حاليًا. حوّلت طلبك للفريق وهيساعدوك.",
            "Sorry, {insurer} isn't among the insurers we currently accept. I've passed you to the team — they'll help."),

        // pre-treatment instructions (sent with the confirmation for some services)
        ["pre_instructions"] = new(
            "📋 تعليمات قبل الموعد:\n{instructions}",
            "📋 Before your visit:\n{instructions}"),

        // post-visit Google review request
        ["review_request"] = new(
            "نتمنى إنك استمتعت بزيارتك لعيادة سمايل لاين 😊\nياريت تشاركنا رأيك بتقييم على جوجل:\n{review_link}",
            "We hope you enjoyed your visit to SmileLine 😊\nWe'd love your feedback — leave us a Google review:\n{review_link}"),

        // unknown_first buttons (4.9)
        ["btn_unknown_book"] = new("احجز", "Book"),
        ["btn_unknown_prices"] = new("الأسعار", "Prices"),
        ["btn_unknown_team"] = new("كلّم الفريق", "Talk to team"),
    };

    public static Message Get(string key)
        => Map.TryGetValue(key, out var message)
            ? message
            : throw new KeyNotFoundException($"BotMessages has no key '{key}'.");

    public static string Get(string key, string language) => Get(key).For(language);

    public static bool Has(string key) => Map.ContainsKey(key);

    public static IReadOnlyCollection<string> Keys => Map.Keys;

    public static IReadOnlyDictionary<string, Message> All => Map;
}
