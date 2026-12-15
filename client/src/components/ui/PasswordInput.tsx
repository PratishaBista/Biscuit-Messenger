import { useState, type ComponentProps } from "react";
import { PasswordVisibilityToggle } from "./PasswordVisibilityToggle";

/** A password field with a button to show what was typed. */
export function PasswordInput(props: Omit<ComponentProps<"input">, "type" | "className">) {
    const [visible, setVisible] = useState(false);
    return (
        <div className="relative">
            <input {...props} type={visible ? "text" : "password"} className="input-field pr-12" />
            <PasswordVisibilityToggle isVisible={visible} onToggle={() => setVisible(!visible)} />
        </div>
    );
}
