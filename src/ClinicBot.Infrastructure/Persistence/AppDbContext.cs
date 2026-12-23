using ClinicBot.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ClinicBot.Infrastructure.Persistence;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Clinic> Clinics => Set<Clinic>();
    public DbSet<WorkingHour> WorkingHours => Set<WorkingHour>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<ReminderOutbox> ReminderOutbox => Set<ReminderOutbox>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<ConversationEvent> ConversationEvents => Set<ConversationEvent>();

    /// <summary>
    /// Hands out appointments.booking_number. A sequence never returns the same value
    /// twice, so two bookings written at the same instant CANNOT be given the same
    /// number — where counting the existing rows and adding one is a read-then-write that
    /// collides under exactly the concurrency the unique index exists to catch. Starts at
    /// 1003 because the demo seeder writes SL-1001 and SL-1002 literally.
    /// A withdrawn booking leaves its number unused: nextval does not roll back, so the
    /// series has gaps. That is the correct trade — a gap is harmless, a duplicate is not.
    /// </summary>
    public const string BookingNumberSequence = "booking_number_seq";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        modelBuilder.HasSequence<long>(BookingNumberSequence).StartsAt(1003).IncrementsBy(1);
    }
}
