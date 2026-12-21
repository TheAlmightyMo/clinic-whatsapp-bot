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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
