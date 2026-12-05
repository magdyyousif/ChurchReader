from __future__ import annotations

import json
import os
import time
from abc import ABC, abstractmethod
from dataclasses import dataclass, field
from pathlib import Path
from typing import Callable, TypeVar

from pydantic import BaseModel

T = TypeVar("T", bound=BaseModel)


@dataclass
class LlmUsageStats:
    calls: int = 0
    cache_hits: int = 0
    input_tokens: int = 0
    output_tokens: int = 0
    queued_for_antigravity: list[Path] = field(default_factory=list)


class AntigravityPendingError(RuntimeError):
    """Raised in Antigravity local-agent mode when prompt bundles were written and await responses."""

    def __init__(self, request_path: Path, response_path: Path) -> None:
        super().__init__(
            f"Antigravity request written to {request_path}. "
            f"Provide JSON matching schema at {response_path} and re-run."
        )
        self.request_path = request_path
        self.response_path = response_path


class LlmAdapter(ABC):
    def __init__(self) -> None:
        self.stats = LlmUsageStats()

    @abstractmethod
    def complete_structured(
        self,
        *,
        stage: str,
        item_key: str,
        system_prompt: str,
        user_prompt: str,
        schema: type[T],
        image_paths: list[Path] | None = None,
    ) -> T:
        """Invoke a Vision/Text LLM and return a Pydantic-validated structured output."""


class GeminiLlmAdapter(LlmAdapter):
    """Default Google Gemini Vision + Structured JSON Outputs adapter (`google-genai` SDK)."""

    def __init__(
        self,
        model: str = "gemini-2.5-flash",
        api_key: str | None = None,
        max_retries: int = 3,
    ) -> None:
        super().__init__()
        self.model = model
        self.api_key = api_key or os.environ.get("GEMINI_API_KEY")
        self.max_retries = max_retries
        if not self.api_key:
            raise ValueError(
                "GEMINI_API_KEY environment variable is required for Gemini API mode "
                "(or use --provider antigravity for local Antigravity execution)."
            )

    def complete_structured(
        self,
        *,
        stage: str,
        item_key: str,
        system_prompt: str,
        user_prompt: str,
        schema: type[T],
        image_paths: list[Path] | None = None,
    ) -> T:
        from google import genai  # type: ignore[import-not-found]
        from google.genai import types  # type: ignore[import-not-found]
        from PIL import Image

        client = genai.Client(api_key=self.api_key)
        contents: list[object] = [user_prompt]
        for img_path in image_paths or []:
            contents.append(Image.open(img_path))

        last_err: Exception | None = None
        for attempt in range(self.max_retries):
            try:
                response = client.models.generate_content(
                    model=self.model,
                    contents=contents,
                    config=types.GenerateContentConfig(
                        system_instruction=system_prompt,
                        response_mime_type="application/json",
                        response_schema=schema,
                        temperature=0.1,
                    ),
                )
                self.stats.calls += 1
                usage = getattr(response, "usage_metadata", None)
                if usage is not None:
                    self.stats.input_tokens += getattr(usage, "prompt_token_count", 0) or 0
                    self.stats.output_tokens += getattr(usage, "candidates_token_count", 0) or 0

                raw_text = response.text or "{}"
                return schema.model_validate_json(raw_text)
            except Exception as exc:
                last_err = exc
                if attempt + 1 < self.max_retries:
                    time.sleep(2 ** attempt)

        raise RuntimeError(f"Gemini stage '{stage}/{item_key}' failed after {self.max_retries} attempts: {last_err}")


class AntigravityLocalAdapter(LlmAdapter):
    """
    Local Antigravity + Gemini execution mode:
    Writes prompt + image path + JSON schema bundles to `queue_dir/<stage>/<item_key>.request.json`
    and reads verified `<item_key>.response.json` files produced locally inside Antigravity.
    """

    def __init__(self, queue_dir: Path) -> None:
        super().__init__()
        self.queue_dir = queue_dir
        self.queue_dir.mkdir(parents=True, exist_ok=True)

    def complete_structured(
        self,
        *,
        stage: str,
        item_key: str,
        system_prompt: str,
        user_prompt: str,
        schema: type[T],
        image_paths: list[Path] | None = None,
    ) -> T:
        stage_dir = self.queue_dir / stage
        stage_dir.mkdir(parents=True, exist_ok=True)
        safe_key = "".join(c if c.isalnum() or c in "-_." else "_" for c in item_key)
        req_path = stage_dir / f"{safe_key}.request.json"
        resp_path = stage_dir / f"{safe_key}.response.json"

        if resp_path.exists():
            self.stats.calls += 1
            return schema.model_validate_json(resp_path.read_text(encoding="utf-8"))

        bundle = {
            "stage": stage,
            "itemKey": item_key,
            "systemPrompt": system_prompt,
            "userPrompt": user_prompt,
            "imagePaths": [str(p.resolve()) for p in (image_paths or [])],
            "jsonSchema": schema.model_json_schema(),
            "expectedResponsePath": str(resp_path.resolve()),
        }
        req_path.write_text(json.dumps(bundle, indent=2, ensure_ascii=False), encoding="utf-8")
        self.stats.queued_for_antigravity.append(req_path)
        raise AntigravityPendingError(req_path, resp_path)


class MockLlmAdapter(LlmAdapter):
    """Deterministic adapter for fast unit tests without external network calls."""

    def __init__(self, handler: Callable[[str, str, type[BaseModel]], BaseModel]) -> None:
        super().__init__()
        self._handler = handler

    def complete_structured(
        self,
        *,
        stage: str,
        item_key: str,
        system_prompt: str,
        user_prompt: str,
        schema: type[T],
        image_paths: list[Path] | None = None,
    ) -> T:
        self.stats.calls += 1
        result = self._handler(stage, item_key, schema)
        return schema.model_validate(result.model_dump(by_alias=True))
