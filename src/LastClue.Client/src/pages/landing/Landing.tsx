import { Fragment, useEffect, useLayoutEffect, useMemo, useRef, type CSSProperties } from "react";
import { t } from "../../i18n";
import {
  Fingerprint, Play,
} from "../../components/icons";
import {
  ArrowRight, Clock, Eye, Fingerprint as FingerprintIcon, Sparkles, Trophy, Users,
} from "lucide-react";
import { useInView } from "../../hooks/useInView";
import { canAnimatePointer, Decode, magneticHandlers, tiltHandlers, Typewriter } from "./effects";
import "./landing.css";

const registerUrl = "/Account/Register";

/** Props for an element that rises in when the page opens, after the given delay. */
const reveal = (delay: number, className = "") => ({
  className: `${className} landing-reveal`.trim(),
  style: { "--delay": `${delay}s` } as CSSProperties,
});

/** Dust motes drifting up through the lamp light: fixed positions, so every visit looks the same. */
function useDust(count: number) {
  return useMemo(() => {
    let seed = 7;
    const next = () => {
      seed = (seed * 9301 + 49297) % 233280;
      return seed / 233280;
    };
    return Array.from({ length: count }, () => ({
      "--x": `${(next() * 100).toFixed(1)}%`,
      "--y": `${(next() * 100).toFixed(1)}%`,
      "--s": `${(1 + next() * 2.2).toFixed(1)}px`,
      "--d": `${(9 + next() * 10).toFixed(1)}s`,
      "--delay": `${(-next() * 18).toFixed(1)}s`,
      "--drift": `${((next() - 0.5) * 60).toFixed(0)}px`,
    }) as CSSProperties);
  }, [count]);
}

function Hero() {
  const heroRef = useRef<HTMLElement>(null);
  const dust = useDust(26);

  // The visitor's pointer is a flashlight: the room stays dark except where it points.
  useEffect(() => {
    const hero = heroRef.current;
    if (!hero || !canAnimatePointer()) return;
    let frame = 0;
    const move = (event: PointerEvent) => {
      const box = hero.getBoundingClientRect();
      const x = ((event.clientX - box.left) / box.width) * 100;
      const y = ((event.clientY - box.top) / box.height) * 100;
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        hero.style.setProperty("--tx", `${x.toFixed(1)}%`);
        hero.style.setProperty("--ty", `${y.toFixed(1)}%`);
        hero.classList.add("has-torch");
      });
    };
    const leave = () => hero.classList.remove("has-torch");
    hero.addEventListener("pointermove", move);
    hero.addEventListener("pointerleave", leave);
    return () => {
      cancelAnimationFrame(frame);
      hero.removeEventListener("pointermove", move);
      hero.removeEventListener("pointerleave", leave);
    };
  }, []);

  return (
    <section className="landing-hero" ref={heroRef}>
      <div className="landing-hero__scene" aria-hidden="true">
        <picture>
          <source media="(max-width: 680px)" srcSet="/img/hero-mobile.webp" />
          <img src="/img/hero.webp" alt="" fetchPriority="high" />
        </picture>
        <span className="landing-hero__lamp" />
        <span className="landing-hero__dust">
          {dust.map((style, index) => <i key={index} style={style} />)}
        </span>
      </div>
      <span className="landing-hero__torch" aria-hidden="true" />
      <div className="landing-hero__content">
        <h1 className="landing-hero__title">
          <span {...reveal(0.3)}>{t("Trust no one.")}</span>
          <em {...reveal(0.55)}>{t("Find the truth.")}</em>
          <img className="landing-stamp" src="/img/stamp-classified.webp" alt="" aria-hidden="true" />
        </h1>
        <p {...reveal(0.85, "landing-hero__intro")}>
          {t("A crime has been committed. Everyone has a secret. One of you is the criminal.")}
          <strong><Typewriter text={t("Can your team uncover the truth before the final clue?")} delay={1700} /></strong>
        </p>
        <div {...reveal(1.1, "landing-hero__actions")}>
          <a className="landing-btn landing-btn--gold" href={registerUrl} {...magneticHandlers()}>
            <Fingerprint className="landing-btn__icon landing-btn__print" />
            {t("Enter the investigation")}
          </a>
          <a className="landing-btn landing-btn--ghost" href="#how-to-play" {...magneticHandlers()}>
            <Play className="landing-btn__icon" />
            {t("Discover how to play")}
          </a>
        </div>
      </div>
    </section>
  );
}

function Steps() {
  const [ref, inView] = useInView<HTMLElement>(0.15);
  const steps = [
    {
      art: "/img/card-role.webp",
      title: t("Get your role"),
      tagline: t("Your identity is your secret."),
      text: t("Join a room with 4 to 8 players. You could be a detective, an innocent, or the criminal. Your role is yours alone."),
    },
    {
      art: "/img/card-question.webp",
      title: t("Question everything"),
      tagline: t("Every answer hides a clue."),
      text: t("Share statements, question suspects and examine clues. Every answer could reveal a hidden truth."),
    },
    {
      art: "/img/card-vote.webp",
      title: t("Make the call"),
      tagline: t("Find the criminal before time runs out."),
      text: t("Detectives cast their votes. Catch the criminal before three rounds are over, or let them escape."),
    },
  ];
  return (
    <section
      ref={ref}
      className={`landing-section landing-how${inView ? " is-visible" : ""}`}
      id="how-to-play"
      aria-labelledby="landing-how"
    >
      <div className="landing-heading">
        <h2 id="landing-how">{t("Every detail matters.")}</h2>
        <p>{t("Three steps. One mystery. Trust no one.")}</p>
      </div>
      <ol className="landing-steps">
        {steps.map((step, index) => (
          <li className="landing-step" key={step.title} {...tiltHandlers()}>
            <div className="landing-step__media" aria-hidden="true">
              <img src={step.art} alt="" loading="lazy" width={640} height={427} />
            </div>
            <div className="landing-step__body">
              <span className="landing-step__no" dir="ltr">
                <Decode value={String(index + 1).padStart(2, "0")} start={inView} delay={500 + index * 150} replayOn=".landing-step" />
              </span>
              <h3>{step.title}</h3>
              <p className="landing-step__tagline">{step.tagline}</p>
              <p className="landing-step__text">{step.text}</p>
            </div>
          </li>
        ))}
      </ol>
    </section>
  );
}

const featureIcon = { size: 22, strokeWidth: 1.5, "aria-hidden": true } as const;

function Features() {
  const [ref, inView] = useInView<HTMLElement>(0.15);

  // Give every stroke of the icons the same length (1) so the hover "draw" animation runs evenly.
  useEffect(() => {
    ref.current
      ?.querySelectorAll(".landing-icon svg > *")
      .forEach((shape) => shape.setAttribute("pathLength", "1"));
  }, [ref]);

  const features = [
    { icon: <Sparkles {...featureIcon} />, title: t("AI-crafted mysteries"), text: t("Fresh cases, suspects, motives and evidence make every investigation unpredictable.") },
    { icon: <Eye {...featureIcon} />, title: t("Secret roles"), text: t("Private identities and information give every player a reason to question what they hear.") },
    { icon: <Users {...featureIcon} />, title: t("Live multiplayer"), text: t("Play together in real time, with 4 to 8 players, wherever you are.") },
    { icon: <Clock {...featureIcon} />, title: t("Three tense rounds"), text: t("A ticking clock keeps the pressure high from the first statement to the final vote.") },
    { icon: <FingerprintIcon {...featureIcon} />, title: t("Evidence reveals"), text: t("Discover public and private clues that can change the direction of an investigation.") },
    { icon: <Trophy {...featureIcon} />, title: t("Competitive rankings"), text: t("Earn points, unlock achievements and rise through the ranks.") },
  ];
  return (
    <section
      ref={ref}
      className={`landing-features${inView ? " is-visible" : ""}`}
      id="features"
      aria-labelledby="landing-features"
    >
      <div className="landing-features__layout">
        <div className="landing-features__intro">
          <h2 id="landing-features">{t("No two cases are the same.")}</h2>
          <p>{t("Every session is a new story. Every player holds a different piece of the truth.")}</p>
        </div>
        <ul className="landing-feature-list">
          {features.map((feature, index) => (
            <li key={feature.title} style={{ "--i": index } as CSSProperties}>
              <span className="landing-icon">{feature.icon}</span>
              <div>
                <h3>{feature.title}</h3>
                <p>{feature.text}</p>
              </div>
              <span className="landing-feature-list__no" dir="ltr">{String(index + 1).padStart(2, "0")}</span>
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}

function Quote() {
  const [ref, inView] = useInView<HTMLElement>(0.2);
  const artRef = useRef<HTMLDivElement>(null);
  const titleRef = useRef<HTMLHeadingElement>(null);
  const titleWords = t("The truth is never the whole story.").split(" ");

  // Number the title's words by the line they land on, so each line can rise on its own.
  useLayoutEffect(() => {
    const title = titleRef.current;
    if (!title) return;
    const markLines = () => {
      let top = Number.NaN;
      let line = -1;
      title.querySelectorAll<HTMLElement>(".landing-word").forEach((word) => {
        if (word.offsetTop !== top) {
          top = word.offsetTop;
          line += 1;
        }
        word.style.setProperty("--line", String(line));
      });
      ref.current?.style.setProperty("--lines", String(line + 1));
    };
    markLines();
    void document.fonts?.ready.then(markLines);
    window.addEventListener("resize", markLines);
    return () => window.removeEventListener("resize", markLines);
  }, [ref]);

  // A light pointer parallax on the board; skipped for touch screens and reduced motion.
  useEffect(() => {
    const section = ref.current;
    const art = artRef.current;
    if (!section || !art || !matchMedia("(pointer: fine) and (prefers-reduced-motion: no-preference)").matches) return;
    let frame = 0;
    const move = (event: PointerEvent) => {
      const box = art.getBoundingClientRect();
      const x = Math.max(-0.5, Math.min(0.5, (event.clientX - box.left) / box.width - 0.5));
      const y = Math.max(-0.5, Math.min(0.5, (event.clientY - box.top) / box.height - 0.5));
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(() => {
        art.style.setProperty("--px", x.toFixed(3));
        art.style.setProperty("--py", y.toFixed(3));
      });
    };
    const reset = () => {
      cancelAnimationFrame(frame);
      art.style.setProperty("--px", "0");
      art.style.setProperty("--py", "0");
    };
    section.addEventListener("pointermove", move);
    section.addEventListener("pointerleave", reset);
    return () => {
      cancelAnimationFrame(frame);
      section.removeEventListener("pointermove", move);
      section.removeEventListener("pointerleave", reset);
    };
  }, [ref]);

  return (
    <section
      ref={ref}
      className={`landing-quote${inView ? " is-visible" : ""}`}
      aria-labelledby="landing-quote"
    >
      <div className="landing-quote__art" ref={artRef} aria-hidden="true">
        <img src="/img/evidence-board.webp" alt="" loading="lazy" />
        <span className="landing-quote__light" />
      </div>
      <div className="landing-quote__copy">
        <h2 id="landing-quote" ref={titleRef}>
          {titleWords.map((word, index) => (
            <Fragment key={index}>
              {index > 0 && " "}
              <span className="landing-word">{word}</span>
            </Fragment>
          ))}
        </h2>
        <p>{t("Piece together statements, connect the evidence and decide who is hiding something. Every clue can change everything.")}</p>
        <figure className="landing-note">
          <img className="landing-note__clip" src="/img/paperclip.webp" alt="" aria-hidden="true" width={198} height={260} />
          <span className="landing-note__mark" aria-hidden="true">&ldquo;</span>
          <p className="landing-note__tag" dir="auto">{t("Field note / 001")}</p>
          <blockquote>{t("“The smallest detail can expose the biggest lie.”")}</blockquote>
          <figcaption className="landing-note__by">{t("Investigation archive — Case 001")}</figcaption>
        </figure>
      </div>
    </section>
  );
}

function CallToAction() {
  const [ref, inView] = useInView<HTMLElement>(0.25);
  const watchRef = useRef<HTMLDivElement>(null);

  // Start the watch's second hand at the real current second, so it keeps true time.
  useEffect(() => {
    watchRef.current?.style.setProperty("--second", String(new Date().getSeconds()));
  }, []);

  return (
    <section
      ref={ref}
      className={`landing-cta${inView ? " is-visible" : ""}`}
      aria-labelledby="landing-cta"
    >
      <div className="landing-cta__layout">
        <div className="landing-cta__content">
          <h2 id="landing-cta">{t("The clock is already ticking.")}</h2>
          <p>{t("Gather your people. Choose your words carefully. The next case starts with you.")}</p>
          <ul className="landing-cta__facts">
            <li>{t("4–8 players")}</li>
            <li>{t("3 rounds")}</li>
            <li>{t("1 criminal")}</li>
          </ul>
          <div className="landing-cta__actions">
            <a className="landing-btn landing-btn--cta" href={registerUrl} {...magneticHandlers()}>
              <Fingerprint className="landing-btn__icon landing-btn__print" />
              <span className="landing-btn__divider" aria-hidden="true" />
              <span>{t("Start a new case")}</span>
              <ArrowRight className="landing-btn__arrow" aria-hidden="true" />
            </a>
            <p className="landing-cta__signin">
              {t("Already an investigator?")} <a href="/Account/Login">{t("Sign in")}</a>
            </p>
          </div>
        </div>
        <div className="landing-watch" ref={watchRef} aria-hidden="true">
          <span className="landing-watch__lamp" />
          <span className="landing-watch__shadow" />
          <div className="landing-watch__body">
            <img src="/img/pocket-watch.webp" alt="" loading="lazy" width={820} height={749} />
            <span className="landing-watch__hand" />
            <span className="landing-watch__hub" />
          </div>
        </div>
      </div>
    </section>
  );
}

export default function Landing() {
  return (
    <div className="landing" data-testid="home-anonymous">
      <Hero />
      <Steps />
      <Features />
      <Quote />
      <CallToAction />
    </div>
  );
}
