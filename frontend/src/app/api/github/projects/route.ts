import { NextResponse } from "next/server";
import { getBackendBaseUrl } from "@/lib/server/backend";

const API_VERSION = "2022-11-28";

// Retry helper with exponential backoff
async function fetchWithRetry<T>(
  url: string,
  options: RequestInit & { timeout?: number },
  retries = 2,
  baseDelay = 1000,
): Promise<T> {
  const { timeout = 15000, ...fetchOptions } = options;
  const controller = new AbortController();
  const timeoutId = setTimeout(() => controller.abort(), timeout);

  try {
    const response = await fetch(url, {
      ...fetchOptions,
      signal: controller.signal,
    });
    clearTimeout(timeoutId);

    if (response.ok) {
      return response.json() as Promise<T>;
    }

    // Retry on 5xx or 429
    if (retries > 0 && (response.status >= 500 || response.status === 429)) {
      const delay = baseDelay * Math.pow(2, 2 - retries);
      await new Promise((r) => setTimeout(r, delay));
      return fetchWithRetry<T>(url, options, retries - 1, baseDelay);
    }

    const text = await response.text().catch(() => "");
    throw new Error(text || `Request failed (${response.status})`);
  } catch (error) {
    clearTimeout(timeoutId);
    if (retries > 0 && error instanceof Error && error.name !== "AbortError") {
      const delay = baseDelay * Math.pow(2, 2 - retries);
      await new Promise((r) => setTimeout(r, delay));
      return fetchWithRetry<T>(url, options, retries - 1, baseDelay);
    }
    throw error;
  }
}

interface Repo {
  name: string;
  description: string | null;
  html_url: string;
  homepage: string | null;
  stargazers_count: number;
  language: string | null;
  topics?: string[];
  languages_url: string;
  fork: boolean;
  pushed_at: string;
}

interface Project {
  title: string;
  description: string;
  tech: string[];
  github: string;
  demo: string;
  featured: boolean;
  stars: number;
}

const baseHeaders: HeadersInit = {
  Accept: "application/vnd.github+json",
  "X-GitHub-Api-Version": API_VERSION,
  "User-Agent": process.env.GITHUB_USER_AGENT ?? "kai-portfolio-site",
};

if (process.env.GITHUB_TOKEN) {
  baseHeaders.Authorization = `Bearer ${process.env.GITHUB_TOKEN}`;
}

async function getGithubUser(): Promise<string> {
  const configuredUser = process.env.GITHUB_USER?.trim();
  if (configuredUser) return configuredUser;

  // Use retry with longer timeout for cold starts
  const resume = await fetchWithRetry<{ personals?: { github?: string } }>(
    `${getBackendBaseUrl()}/api/resumes/latest`,
    { cache: "no-store", timeout: 20000 }, // 20s timeout + retry
  );

  const profileUrl = resume.personals?.github;
  if (!profileUrl) {
    throw new Error("Set GITHUB_USER or add a GitHub URL to the resume profile.");
  }

  let url: URL;
  try {
    url = new URL(profileUrl);
  } catch {
    throw new Error("The resume GitHub profile URL is invalid.");
  }
  if (url.hostname !== "github.com" && url.hostname !== "www.github.com") {
    throw new Error("The resume GitHub profile URL must use github.com.");
  }

  const githubUser = url.pathname.split("/").filter(Boolean)[0];
  if (!githubUser || !/^[a-z\d](?:[a-z\d-]{0,37}[a-z\d])?$/i.test(githubUser)) {
    throw new Error("The resume GitHub profile URL does not contain a valid username.");
  }
  return githubUser;
}

async function fetchProjects(): Promise<Project[]> {
  const githubUser = await getGithubUser();

  // Fetch repos with retry for cold starts
  const data = await fetchWithRetry<Repo[]>(
    `https://api.github.com/users/${encodeURIComponent(githubUser)}/repos?per_page=20&sort=updated`,
    { headers: baseHeaders, timeout: 15000 },
  );

  const filtered = data
    .filter((repo) => !repo.fork)
    .sort((a, b) =>
      b.stargazers_count === a.stargazers_count
        ? new Date(b.pushed_at).getTime() - new Date(a.pushed_at).getTime()
        : b.stargazers_count - a.stargazers_count,
    );

  // Fetch languages with retry (parallel, individual retries)
  const languageLists = await Promise.all(
    filtered.map(async (repo) => {
      try {
        const langData = await fetchWithRetry<Record<string, number>>(
          repo.languages_url,
          { headers: baseHeaders, timeout: 10000 },
        );
        return Object.keys(langData);
      } catch {
        return repo.language ? [repo.language] : [];
      }
    }),
  );

  const dotnetFiltered = filtered
    .map((repo, idx) => ({ repo, langs: languageLists[idx] }))
    .filter(({ repo, langs }) => {
      const combined = [...langs, repo.language ?? ""]
        .filter(Boolean)
        .map((l) => l.toLowerCase());
      return combined.some(
        (l) =>
          l.includes("c#") ||
          l.includes("csharp") ||
          l.includes(".net") ||
          l.includes("javascript") ||
          l.includes("typescript") ||
          l.includes("js") ||
          l.includes("ts"),
      );
    })
    .slice(0, 8);

  return dotnetFiltered.map(({ repo, langs }, idx) => ({
    title: repo.name,
    description:
      repo.description ??
      "No description provided. Pulling details from GitHub.",
    tech: langs.length
      ? langs.slice(0, 6)
      : repo.language
        ? [repo.language]
        : [],
    github: repo.html_url,
    demo:
      repo.homepage && repo.homepage.trim() !== ""
        ? repo.homepage
        : repo.html_url,
    featured: idx < 2,
    stars: repo.stargazers_count,
  }));
}

export async function GET() {
  try {
    const projects = await fetchProjects();
    return NextResponse.json(
      { projects },
      {
        status: 200,
        headers: {
          "Cache-Control": "s-maxage=3600, stale-while-revalidate=1800",
        },
      },
    );
  } catch (error) {
    console.error("Unable to load GitHub projects.", error);
    const message =
      error instanceof Error &&
      error.message.startsWith("Set GITHUB_USER or add a GitHub URL")
        ? error.message
        : "GitHub projects are temporarily unavailable.";
    return NextResponse.json(
      { error: message },
      {
        status: 503,
        headers: { "Cache-Control": "no-store" },
      },
    );
  }
}
