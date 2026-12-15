import { useEffect, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { ArrowLeft } from "lucide-react";
import { BlockButton } from "../../components/chat/BlockButton";
import { ChatConnectionStats } from "../../components/chat/ChatConnectionStats";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { FormField } from "../../components/ui/FormField";
import { useAuth } from "../../context/auth";
import { useChat } from "../../context/chat";
import { useNerdStats } from "../../hooks/useNerdStats";
import { getErrorMessage } from "../../lib/errors";
import { newPasswordSchema } from "../../lib/password";
import { cn } from "../../lib/utils";
import { api } from "../../services/api";

export default function Settings() {
    const { user } = useAuth();
    const { selectContact } = useChat();
    const { error, ...account } = useAccountSettings();

    // An open conversation counts as being read, and it isn't on screen here.
    useEffect(() => selectContact(null), [selectContact]);

    return (
        <div className="flex flex-col gap-2 h-full font-pixel">
            <header className="bevel-inset flex items-center gap-3 px-3 py-2 shrink-0">
                <Link to="/chat" className="btn px-2 py-1.5" aria-label="Back to chat">
                    <ArrowLeft size={16} aria-hidden />
                </Link>
                <h1 className="text-base">Settings</h1>
            </header>

            <div className="bevel-inset bg-surface flex-1 min-h-0 overflow-y-auto">
                <div className="max-w-xl mx-auto p-4 md:p-6 space-y-8">
                    <Section title="Account">
                        <p>Username: {user?.userName}</p>
                        <p className="break-all">Email: {user?.email}</p>
                        <p className="text-base text-text-muted">Other people see your username, never your email.</p>
                    </Section>
                    <ErrorMessage message={error} />
                    <Privacy {...account} />
                    <ConnectionMode {...account} />
                    <NerdStatsSetting />
                    <BlockedPeople />
                    <ChangePassword />
                    <OtherDevices />
                </div>
            </div>
        </div>
    );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
    return (
        <section className="space-y-3 leading-tight">
            <h2 className="font-small-pixel font-bold text-xs border-b-2 border-border pb-1">{title}</h2>
            {children}
        </section>
    );
}

interface AccountSettings {
    hideIpInCalls: boolean;
    showOnlineStatus: boolean;
    sendReadReceipts: boolean;
    relayAvailable: boolean;
}

/** Settings stored on the account, so they apply on every device. */
function useAccountSettings() {
    const [settings, setSettings] = useState<AccountSettings | null>(null);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState("");

    useEffect(() => {
        api.get("/settings")
            .then((response) => setSettings(response.data.data))
            .catch((err) => setError(getErrorMessage(err, "Couldn't load your settings.")));
    }, []);

    const save = async (change: Partial<Omit<AccountSettings, "relayAvailable">>) => {
        setSaving(true);
        setError("");
        try {
            const response = await api.patch("/settings", change);
            setSettings(response.data.data);
        } catch (err) {
            setError(getErrorMessage(err, "Couldn't save. Try again."));
        } finally {
            setSaving(false);
        }
    };

    return { settings, locked: !settings || saving, error, save: (change: Parameters<typeof save>[0]) => void save(change) };
}

type AccountSettingsProps = Omit<ReturnType<typeof useAccountSettings>, "error">;

function Privacy({ settings, locked, save }: AccountSettingsProps) {
    return (
        <Section title="Privacy">
            <fieldset disabled={locked} className="space-y-3">
                <Choice type="checkbox" label="Show when I'm online" checked={settings?.showOnlineStatus ?? false} onChange={(on) => save({ showOnlineStatus: on })}>
                    Turn this off and you look offline to everyone, and nobody sees you typing. You won't see who else is
                    online either. People can still message and call you, so someone who calls could tell that you're there.
                </Choice>
                <Choice type="checkbox" label="Send read receipts" checked={settings?.sendReadReceipts ?? false} onChange={(on) => save({ sendReadReceipts: on })}>
                    Turn this off and people can't tell that you read their messages. You won't get receipts from them either.
                </Choice>
            </fieldset>
        </Section>
    );
}

/** Always relay is stored as hideIpInCalls: hiding the IP address is what it is for. */
function ConnectionMode({ settings, locked, save }: AccountSettingsProps) {
    const alwaysRelay = settings?.hideIpInCalls ?? false;

    return (
        <Section title="How calls connect">
            <fieldset disabled={locked} className="space-y-3">
                <Choice type="radio" name="mode" label="Automatic" checked={settings !== null && !alwaysRelay} onChange={() => save({ hideIpInCalls: false })}>
                    Connects directly when it can, and through a relay when the network blocks that. Fastest, but the
                    other person could see your IP address.
                </Choice>
                <Choice type="radio" name="mode" label="Always relay" checked={alwaysRelay} disabled={settings?.relayAvailable === false} onChange={() => save({ hideIpInCalls: true })}>
                    Always goes through our TURN relay, which hides your IP address from the other person. Adds a
                    little delay.
                </Choice>
            </fieldset>
            {settings && !settings.relayAvailable && (
                <p className="text-base bg-[#FFD700]/50 px-2 py-1" role="status">
                    {alwaysRelay
                        ? "The relay server isn't available, so you can't make or answer calls in this mode."
                        : "Always relay isn't available: this server has no relay set up."}
                </p>
            )}
        </Section>
    );
}

interface ChoiceProps {
    type: "radio" | "checkbox";
    name?: string;
    label: string;
    checked: boolean;
    disabled?: boolean;
    onChange: (checked: boolean) => void;
    children: ReactNode;
}

function Choice({ type, name, label, checked, disabled, onChange, children }: ChoiceProps) {
    return (
        <label className={cn("flex items-start gap-3", disabled && "opacity-50")}>
            <input
                type={type}
                name={name}
                checked={checked}
                disabled={disabled}
                onChange={(e) => onChange(e.target.checked)}
                className="appearance-auto size-5 mt-0.5 shrink-0 accent-black"
            />
            <span>
                {label}
                <span className="block text-base text-text-muted">{children}</span>
            </span>
        </label>
    );
}

function NerdStatsSetting() {
    const [enabled, setEnabled] = useNerdStats();
    return (
        <Section title="Stats for nerds">
            <Choice type="checkbox" label="Show stats for nerds" checked={enabled} onChange={setEnabled}>
                Shows how your calls really connect: the route, delay, packet loss and encryption. Click any line to see
                what it means. Saved in this browser only.
            </Choice>
            {enabled && <ChatConnectionStats />}
        </Section>
    );
}

function BlockedPeople() {
    const { state } = useChat();
    const blocked = state.contacts.filter((c) => c.isBlocked);
    return (
        <Section title="Blocked people">
            <p className="text-base text-text-muted">
                You can't message or call each other, and neither of you sees when the other is online. They aren't told.
            </p>
            {state.contactsLoaded && blocked.length === 0 && <p>You haven't blocked anyone.</p>}
            <ul className="space-y-2">
                {blocked.map((contact) => (
                    <li key={contact.id} className="flex items-center justify-between gap-3">
                        <span className="truncate">{contact.userName}</span>
                        <BlockButton contact={contact} />
                    </li>
                ))}
            </ul>
        </Section>
    );
}

const passwordSchema = z.object({
    currentPassword: z.string().min(1, "Enter your current password"),
    newPassword: newPasswordSchema,
});

type PasswordForm = z.infer<typeof passwordSchema>;

function ChangePassword() {
    const { user } = useAuth();
    const [error, setError] = useState("");
    const [done, setDone] = useState(false);
    const { register, handleSubmit, reset, formState: { errors, isSubmitting } } = useForm<PasswordForm>({
        resolver: zodResolver(passwordSchema),
    });

    const onSubmit = async (data: PasswordForm) => {
        setError("");
        setDone(false);
        try {
            await api.post("/settings/password", data);
            reset();
            setDone(true);
        } catch (err) {
            setError(getErrorMessage(err));
        }
    };

    return (
        <Section title="Password">
            <form onSubmit={handleSubmit(onSubmit)} className="space-y-4">
                {/* Tells password managers which account this is. */}
                <input type="text" autoComplete="username" value={user?.userName ?? ""} readOnly hidden />
                <FormField label="Current password" error={errors.currentPassword?.message}>
                    <input {...register("currentPassword")} type="password" autoComplete="current-password" aria-label="Current password" className="input-field" />
                </FormField>
                <FormField label="New password" error={errors.newPassword?.message}>
                    <input {...register("newPassword")} type="password" autoComplete="new-password" aria-label="New password" className="input-field" />
                </FormField>
                <ErrorMessage message={error} />
                {done && <p role="status">Password changed. Your other devices were logged out.</p>}
                <button type="submit" disabled={isSubmitting} className="btn btn-primary py-2 disabled:opacity-50">
                    Change password
                </button>
            </form>
        </Section>
    );
}

function OtherDevices() {
    const [status, setStatus] = useState<"idle" | "busy" | "done">("idle");
    const [error, setError] = useState("");

    const logoutOthers = async () => {
        setStatus("busy");
        setError("");
        try {
            await api.post("/settings/logout-others");
            setStatus("done");
        } catch (err) {
            setStatus("idle");
            setError(getErrorMessage(err));
        }
    };

    return (
        <Section title="Other devices">
            <p className="text-base text-text-muted">Lost a phone, or stayed logged in somewhere else? This keeps only this browser logged in.</p>
            <button type="button" onClick={() => void logoutOthers()} disabled={status === "busy"} className="btn py-2 disabled:opacity-50">
                Log out other devices
            </button>
            {status === "done" && <p role="status">Other devices were logged out.</p>}
            <ErrorMessage message={error} />
        </Section>
    );
}
