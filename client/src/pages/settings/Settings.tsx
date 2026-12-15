import { useEffect, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { useForm } from "react-hook-form";
import { z } from "zod";
import { zodResolver } from "@hookform/resolvers/zod";
import { ArrowLeft } from "lucide-react";
import { ErrorMessage } from "../../components/ui/ErrorMessage";
import { FormField } from "../../components/ui/FormField";
import { useAuth } from "../../context/auth";
import { useChat } from "../../context/chat";
import { getErrorMessage } from "../../lib/errors";
import { newPasswordSchema } from "../../lib/password";
import { api } from "../../services/api";

export default function Settings() {
    const { user } = useAuth();
    const { selectContact } = useChat();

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
                    <CallPrivacy />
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

interface CallSettings {
    hideIpInCalls: boolean;
    relayAvailable: boolean;
}

function CallPrivacy() {
    const [settings, setSettings] = useState<CallSettings | null>(null);
    const [saving, setSaving] = useState(false);
    const [error, setError] = useState("");

    useEffect(() => {
        api.get("/settings")
            .then((response) => setSettings(response.data.data))
            .catch((err) => setError(getErrorMessage(err, "Couldn't load your call settings.")));
    }, []);

    const save = async (hideIpInCalls: boolean) => {
        setSaving(true);
        setError("");
        try {
            const response = await api.put("/settings", { hideIpInCalls });
            setSettings(response.data.data);
        } catch (err) {
            setError(getErrorMessage(err, "Couldn't save. Try again."));
        } finally {
            setSaving(false);
        }
    };

    const hidden = settings?.hideIpInCalls ?? false;
    // Without a relay it can't be turned on, but it can always be turned off.
    const locked = !settings || saving || (!settings.relayAvailable && !hidden);

    return (
        <Section title="Calls">
            <label className="flex items-start gap-3">
                <input
                    type="checkbox"
                    checked={hidden}
                    disabled={locked}
                    onChange={(e) => void save(e.target.checked)}
                    className="appearance-auto size-5 mt-0.5 shrink-0 accent-black"
                />
                <span>
                    Hide my IP in calls
                    <span className="block text-base text-text-muted">
                        Calls normally connect directly, so the other person could see your IP address. With this on,
                        yours go through our relay server instead. Calls may have a little more delay.
                    </span>
                </span>
            </label>
            {settings && !settings.relayAvailable && (
                <p className="text-base bg-[#FFD700]/50 px-2 py-1" role="status">
                    {hidden
                        ? "The relay server isn't available, so you can't make or answer calls while this is on."
                        : "Not available: this server has no relay set up."}
                </p>
            )}
            <ErrorMessage message={error} />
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
