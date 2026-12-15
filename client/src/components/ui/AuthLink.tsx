import { Link } from "react-router-dom";

/** The small links under the login, register and password forms. */
export function AuthLink({ to, children }: { to: string; children: string }) {
    return (
        <Link
            to={to}
            className="text-text-muted hover:text-text-main transition-colors text-xs font-small-pixel underline decoration-dotted underline-offset-4 uppercase"
        >
            {children}
        </Link>
    );
}
